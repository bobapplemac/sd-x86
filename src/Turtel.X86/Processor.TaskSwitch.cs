namespace Turtel.X86;

public sealed partial class Processor
{
    private enum TaskTransfer { Jump, Call, Return }
    private const uint DebugTaskSwitch = 1 << 15;
    private bool taskSwitched;
    private bool taskDebugTrap;

    private uint SwitchTask(ushort selector, TaskTransfer transfer, uint returnAddress,
        uint savedFlags, uint? errorCode = null, bool external = false)
    {
        bool returning = transfer == TaskTransfer.Return;
        byte invalidSelector = returning ? (byte)10 : (byte)13;
        uint selectorError = SelectorErrorCode(selector, external);
        if (!TryFindSegmentDescriptor(selector, globalOnly: true, out uint newDescriptorAddress))
            throw new CpuFault(invalidSelector, selectorError, "The task selector does not name a GDT entry.");

        SegmentState task = DecodeDescriptor(selector, ReadDescriptorValue(newDescriptorAddress));
        int type = task.Attributes & 0x1f;
        if (returning ? type is not (3 or 11) : type is not (1 or 9))
            throw new CpuFault(invalidSelector, selectorError, "The target TSS has an invalid type or busy state.");
        if ((task.Attributes & 0x80) == 0)
            throw new CpuFault(11, selectorError, "The target TSS is not present.");

        bool is32 = (type & 8) != 0;
        if (task.Limit < (is32 ? 0x67u : 0x2bu))
            throw new CpuFault(10, selectorError, "The target TSS is too short.");
        SegmentState oldTask = TaskRegister;
        int oldType = oldTask.Attributes & 0x9f;
        if (!TryFindSegmentDescriptor(oldTask.Selector, globalOnly: true, out uint oldDescriptorAddress) ||
            oldType is not (0x83 or 0x8b) || oldTask.Limit < (oldType == 0x8b ? 0x67u : 0x2bu))
            throw new CpuFault(10, SelectorErrorCode(oldTask.Selector, external), "The current TSS is invalid.");

        int width = is32 ? 4 : 2;
        uint newCr3 = is32 ? ReadTaskValue(task, 0x1c, 4) : Cr3;
        uint newEip = ReadTaskValue(task, is32 ? 0x20u : 0x0eu, width);
        uint flags = ReadTaskValue(task, is32 ? 0x24u : 0x10u, width);
        Span<uint> newRegisters = stackalloc uint[8];
        uint generalOffset = is32 ? 0x28u : 0x12u;
        // 16-bit TSS values specify the low halves only. The core zero-extends them.
        for (int index = 0; index < newRegisters.Length; index++)
            newRegisters[index] = ReadTaskValue(task, generalOffset + (uint)(index * width), width);

        uint segmentOffset = is32 ? 0x48u : 0x22u;
        ushort es = (ushort)ReadTaskValue(task, segmentOffset, 2);
        ushort cs = (ushort)ReadTaskValue(task, segmentOffset + (uint)width, 2);
        ushort ss = (ushort)ReadTaskValue(task, segmentOffset + (uint)(width * 2), 2);
        ushort ds = (ushort)ReadTaskValue(task, segmentOffset + (uint)(width * 3), 2);
        ushort fs = is32 ? (ushort)ReadTaskValue(task, 0x58, 2) : (ushort)0;
        ushort gs = is32 ? (ushort)ReadTaskValue(task, 0x5c, 2) : (ushort)0;
        ushort ldt = (ushort)ReadTaskValue(task, is32 ? 0x60u : 0x2au, 2);
        bool debug = is32 && (ReadTaskValue(task, 0x64, 2) & 1) != 0;

        if (returning)
            savedFlags &= ~NestedTask;
        SaveTask(oldTask, oldType == 0x8b, returnAddress, savedFlags);
        if (transfer != TaskTransfer.Call)
        {
            uint access = ReadLinear(unchecked(oldDescriptorAddress + 5), 1, supervisor: true);
            WriteLinear(unchecked(oldDescriptorAddress + 5), 1, access & ~2u, supervisor: true);
        }
        if (transfer == TaskTransfer.Call)
        {
            WriteTaskValue(task, 0, 2, oldTask.Selector);
            flags |= NestedTask;
        }
        if (!returning)
            WriteLinear(unchecked(newDescriptorAddress + 5), 1, (byte)(task.Attributes | 2), supervisor: true);

        // Selector and segment checks below run in the incoming task's context.
        TaskRegister = task with { Attributes = (ushort)(task.Attributes | 2) };
        Cr0 |= TaskSwitched;
        SetDebugControl(debugControl & ~0x55u); // Clear local breakpoint enables.
        debugAccessMatches = 0;
        interruptInhibition = stackSegmentInhibition = 0;
        pendingString = null;
        taskSwitched = true;
        Eip = newEip;
        EFlags = 2 | (flags & (WritableFlags32 | Resume | Virtual8086));
        newRegisters.CopyTo(registers);
        Cs = new SegmentState(cs, 0, 0, 0);
        Ss = new SegmentState(ss, 0, 0, 0);
        Es = new SegmentState(es, 0, 0, 0);
        Ds = new SegmentState(ds, 0, 0, 0);
        Fs = new SegmentState(fs, 0, 0, 0);
        Gs = new SegmentState(gs, 0, 0, 0);
        Ldtr = new SegmentState(ldt, 0, 0, 0);
        if (is32 && (Cr0 & PagingEnable) != 0)
        {
            if ((Cr4 & PhysicalAddressExtension) != 0)
                LoadDirectoryPointers(newCr3);
            ClearTranslations();
            Cr3 = newCr3;
        }

        LoadTaskLdt(ldt, external);
        if (InVirtual8086Mode)
        {
            Cs = Virtual8086Segment(cs);
            Ss = Virtual8086Segment(ss);
            Es = Virtual8086Segment(es);
            Ds = Virtual8086Segment(ds);
            Fs = Virtual8086Segment(fs);
            Gs = Virtual8086Segment(gs);
        }
        else
        {
            Cs = LoadTaskCode(cs, external);
            int privilege = CurrentPrivilegeLevel;
            Ss = LoadProtectedDataSegment(Segment.Ss, ss, privilege, invalidVector: 10, external: external);
            Es = LoadProtectedDataSegment(Segment.Es, es, privilege, invalidVector: 10, external: external);
            Ds = LoadProtectedDataSegment(Segment.Ds, ds, privilege, invalidVector: 10, external: external);
            Fs = LoadProtectedDataSegment(Segment.Fs, fs, privilege, invalidVector: 10, external: external);
            Gs = LoadProtectedDataSegment(Segment.Gs, gs, privilege, invalidVector: 10, external: external);
        }
        RequireSegmentRange(Cs.Limit, newEip, 1);
        if (errorCode is uint error)
            registers[EspRegister] = PushInterruptFrame(Ss, registers[EspRegister], width, supervisor: CurrentPrivilegeLevel < 3, [error]);
        taskDebugTrap = debug;
        return newEip;
    }

    private void SaveTask(SegmentState task, bool is32, uint returnAddress, uint flags)
    {
        int width = is32 ? 4 : 2;
        WriteTaskValue(task, is32 ? 0x20u : 0x0eu, width, returnAddress);
        WriteTaskValue(task, is32 ? 0x24u : 0x10u, width, flags);
        uint generalOffset = is32 ? 0x28u : 0x12u;
        for (int index = 0; index < registers.Length; index++)
            WriteTaskValue(task, generalOffset + (uint)(index * width), width, registers[index]);

        uint segmentOffset = is32 ? 0x48u : 0x22u;
        WriteTaskValue(task, segmentOffset, width, Es.Selector);
        WriteTaskValue(task, segmentOffset + (uint)width, width, Cs.Selector);
        WriteTaskValue(task, segmentOffset + (uint)(width * 2), width, Ss.Selector);
        WriteTaskValue(task, segmentOffset + (uint)(width * 3), width, Ds.Selector);
        if (is32)
        {
            WriteTaskValue(task, 0x58, 4, Fs.Selector);
            WriteTaskValue(task, 0x5c, 4, Gs.Selector);
        }
    }

    private void LoadTaskLdt(ushort selector, bool external)
    {
        if ((selector & ~3) == 0)
            return;
        if (!TryFindSegmentDescriptor(selector, globalOnly: true, out uint address))
            throw new CpuFault(10, SelectorErrorCode(selector, external), "The new task's LDT selector is invalid.");
        SegmentState ldt = DecodeDescriptor(selector, ReadDescriptorValue(address));
        if ((ldt.Attributes & 0x9f) != 0x82)
            throw new CpuFault(10, SelectorErrorCode(selector, external), "The new task's LDT descriptor is invalid.");
        Ldtr = ldt;
    }

    private SegmentState LoadTaskCode(ushort selector, bool external)
    {
        uint error = SelectorErrorCode(selector, external);
        if (!TryFindSegmentDescriptor(selector, globalOnly: false, out uint address))
            throw new CpuFault(10, error, "The new task's code selector is invalid.");
        SegmentState code = DecodeDescriptor(selector, ReadDescriptorValue(address));
        int privilege = (code.Attributes >> 5) & 3;
        bool conforming = (code.Attributes & 4) != 0;
        if ((code.Attributes & 0x18) != 0x18 || (conforming ? privilege > (selector & 3) : privilege != (selector & 3)))
            throw new CpuFault(10, error, "The new task's code descriptor is invalid.");
        if ((code.Attributes & 0x80) == 0)
            throw new CpuFault(11, error, "The new task's code descriptor is not present.");
        return MarkDescriptorAccessed(code, address);
    }

    private uint ReadTaskValue(SegmentState task, uint offset, int bytes) =>
        ReadLinear(unchecked(task.Base + offset), bytes, supervisor: true);

    private void WriteTaskValue(SegmentState task, uint offset, int bytes, uint value) =>
        WriteLinear(unchecked(task.Base + offset), bytes, value, supervisor: true);

    private static uint SelectorErrorCode(ushort selector, bool external) =>
        ((uint)selector & 0xfffc) | (external ? 1u : 0u);

    private void DispatchTaskDebugTrap()
    {
        if (!taskDebugTrap)
            return;

        taskDebugTrap = false;
        debugStatus |= DebugTaskSwitch;
        Eip = EnterInterrupt(1, Eip, InterruptSource.Trap);
    }
}
