namespace Turtel.X86;

public sealed partial class Processor
{
    private const uint Trap = 1 << 8;
    private const uint NestedTask = 1 << 14;
    private const uint AlignmentCheck = 1 << 18;
    private const uint WritableFlags16 = 0x0000_7fd5;
    private const uint WritableFlags32 = 0x0024_7fd5;

    // Set to two while executing STI or MOV SS. Retirement counts down the current instruction.
    private int interruptInhibition;
    private int stackSegmentInhibition;
    private bool nmiBlocked;

    public bool Halted { get; private set; }
    public bool CanAcceptMaskableInterrupt => !Shutdown && (EFlags & InterruptEnable) != 0 && interruptInhibition == 0;

    public bool DeliverMaskableInterrupt(byte vector)
    {
        if (!CanAcceptMaskableInterrupt)
            return false;

        DispatchHardwareInterrupt(vector);
        return true;
    }

    /// <summary>Accepts a non-maskable interrupt at an instruction boundary when possible.</summary>
    public bool DeliverNonMaskableInterrupt()
    {
        if (Shutdown || nmiBlocked || stackSegmentInhibition != 0)
            return false;

        nmiBlocked = true;
        DispatchHardwareInterrupt(2);
        return true;
    }

    private void DispatchHardwareInterrupt(byte vector)
    {
        try
        {
            Eip = EnterInterrupt(vector, Eip, InterruptSource.Hardware, external: true);
            DispatchTaskDebugTrap();
        }
        catch (CpuFault fault)
        {
            DeliverFault(fault, external: true);
        }
        Halted = false;
        WaitingForFloatingPoint = false;
        pendingString = null;
        debugAccessMatches = 0;
    }

    private void ResetInterruptState()
    {
        interruptInhibition = stackSegmentInhibition = 0;
        nmiBlocked = false;
    }

    private void ChangeInterruptFlag(bool enable)
    {
        if (CurrentPrivilegeLevel > ((EFlags >> 12) & 3))
            throw new CpuFault(13, 0, "Changing IF requires I/O privilege.");

        if (enable)
        {
            if ((EFlags & InterruptEnable) == 0)
                interruptInhibition = 2;
            EFlags |= InterruptEnable;
        }
        else
        {
            EFlags &= ~InterruptEnable;
        }
    }

    private uint EnterInterrupt(byte vector, uint returnAddress, InterruptSource source,
        uint? errorCode = null, bool external = false, bool setSavedResume = true)
    {
        if (vector == 1)
            debugControl &= ~DebugRegisterAccess;
        if ((Cr0 & ProtectionEnable) == 0)
        {
            uint vectorOffset = (uint)vector * 4;
            if (vectorOffset + 3 > Idtr.Limit)
                throw new CpuFault(13, 0, "Real-address interrupt vector exceeds the IDT limit.");
            uint entry = ReadLinear(unchecked(Idtr.Base + vectorOffset), 4);
            registers[4] = PushInterruptFrame(Ss, registers[4], 2, supervisor: false,
                [EFlags, Cs.Selector, returnAddress]);
            EFlags &= ~(InterruptEnable | Trap | AlignmentCheck | Resume);
            ushort selector = (ushort)(entry >> 16);
            Cs = new SegmentState(selector, (uint)selector << 4, 0xffff, 0x9b);
            interruptInhibition = stackSegmentInhibition = 0;
            return (ushort)entry;
        }

        uint gateOffset = (uint)vector * 8;
        uint gateError = gateOffset | 2u | (external ? 1u : 0u);
        if (gateOffset + 7 > Idtr.Limit)
            throw new CpuFault(13, gateError, "Interrupt gate exceeds the IDT limit.");
        uint gateAddress = unchecked(Idtr.Base + gateOffset);
        uint low = ReadLinear(gateAddress, 4, supervisor: true);
        uint high = ReadLinear(unchecked(gateAddress + 4), 4, supervisor: true);
        int descriptor = (int)(high >> 8) & 0xff;
        int type = descriptor & 0x1f;
        if (type is not (0x5 or 0x6 or 0x7 or 0xe or 0xf))
            throw new CpuFault(13, gateError, "Invalid interrupt gate type.");
        if (source == InterruptSource.Software && CurrentPrivilegeLevel > ((descriptor >> 5) & 3))
            throw new CpuFault(13, gateError, "Interrupt gate privilege check failed.");
        if ((descriptor & 0x80) == 0)
            throw new CpuFault(11, gateError, "Interrupt gate is not present.");
        uint savedFlags = EFlags;
        if (source == InterruptSource.Software)
            savedFlags &= ~Resume;
        else if ((source == InterruptSource.Fault && setSavedResume) ||
            ((source is InterruptSource.Hardware or InterruptSource.Trap) && pendingString is not null))
            savedFlags |= Resume;
        if (type == 0x5)
            return SwitchTask((ushort)(low >> 16), TaskTransfer.Call, returnAddress, savedFlags, errorCode, external);

        int width = (type & 8) != 0 ? 4 : 2;
        bool fromVirtual8086 = InVirtual8086Mode;
        if (fromVirtual8086 && width != 4)
            throw new CpuFault(13, gateError, "A virtual-8086 interrupt requires a 32-bit gate.");
        uint offset = low & 0xffff;
        if (width == 4)
            offset |= high & 0xffff_0000;
        ushort codeSelector = (ushort)(low >> 16);
        int oldPrivilege = CurrentPrivilegeLevel;
        SegmentState target = ReadInterruptCode(codeSelector, offset, out uint descriptorAddress, external);
        int descriptorPrivilege = (target.Attributes >> 5) & 3;
        uint codeError = ((uint)codeSelector & 0xfffc) | (external ? 1u : 0u);
        if (descriptorPrivilege > oldPrivilege ||
            (fromVirtual8086 && (descriptorPrivilege != 0 || (target.Attributes & 4) != 0)))
            throw new CpuFault(13, codeError, "The interrupt handler's code privilege is invalid.");

        int privilege = (target.Attributes & 4) != 0 ? oldPrivilege : descriptorPrivilege;
        target = MarkDescriptorAccessed(target, descriptorAddress) with { Selector = (ushort)((codeSelector & ~3) | privilege) };
        Span<uint> frame = stackalloc uint[10];
        int entries = 0;
        SegmentState stack = Ss;
        uint pointer = registers[4];
        if (privilege < oldPrivilege)
        {
            (stack, pointer) = ReadInterruptStack(privilege, external);
            if (fromVirtual8086)
            {
                frame[entries++] = Gs.Selector;
                frame[entries++] = Fs.Selector;
                frame[entries++] = Ds.Selector;
                frame[entries++] = Es.Selector;
            }
            frame[entries++] = Ss.Selector;
            frame[entries++] = registers[4];
        }
        frame[entries++] = savedFlags;
        frame[entries++] = Cs.Selector;
        frame[entries++] = returnAddress;
        if (errorCode is uint error)
            frame[entries++] = error;
        registers[4] = PushInterruptFrame(stack, pointer, width, supervisor: privilege < 3, frame[..entries]);
        Ss = stack;
        Cs = target;
        if (fromVirtual8086)
            Es = Ds = Fs = Gs = default;
        EFlags &= ~(Trap | NestedTask | Resume | Virtual8086);
        if ((type & 1) == 0)
            EFlags &= ~InterruptEnable;
        interruptInhibition = stackSegmentInhibition = 0;
        return offset;
    }

    private uint ReturnFromInterrupt(int width, uint next)
    {
        // IRET unblocks NMI even when it faults while checking the return frame.
        nmiBlocked = false;
        CheckVirtual8086Iopl();
        if (!InVirtual8086Mode && (EFlags & NestedTask) != 0 && (Cr0 & ProtectionEnable) != 0)
        {
            if ((TaskRegister.Selector & ~3) == 0 || TaskRegister.Limit < 1)
                throw new CpuFault(10, SelectorErrorCode(TaskRegister.Selector, external: false), "The current TSS has no task link.");
            ushort backlink = (ushort)ReadTaskValue(TaskRegister, 0, 2);
            return SwitchTask(backlink, TaskTransfer.Return, next, EFlags);
        }

        uint offset = ReadStack(width);
        ushort selector = (ushort)ReadStack(width, (uint)width);
        uint restoredFlags = ReadStack(width, (uint)(width * 2));
        int oldPrivilege = CurrentPrivilegeLevel;
        if (width == 4 && (Cr0 & ProtectionEnable) != 0 && oldPrivilege == 0 &&
            (restoredFlags & Virtual8086) != 0)
            return EnterVirtual8086FromIret(offset, selector, restoredFlags);

        int newPrivilege = oldPrivilege;
        SegmentState target;
        SegmentState returnStack = default;
        uint returnPointer = 0;
        if ((Cr0 & ProtectionEnable) == 0 || InVirtual8086Mode)
        {
            RequireSegmentRange(0xffff, offset, 1);
            target = InVirtual8086Mode
                ? Virtual8086Segment(selector)
                : new SegmentState(selector, (uint)selector << 4, 0xffff, 0x9b);
        }
        else
        {
            newPrivilege = selector & 3;
            target = ReadInterruptCode(selector, offset, out uint descriptorAddress);
            int descriptorPrivilege = (target.Attributes >> 5) & 3;
            bool conforming = (target.Attributes & 4) != 0;
            if (newPrivilege < oldPrivilege || (conforming ? descriptorPrivilege > newPrivilege : descriptorPrivilege != newPrivilege))
                throw new CpuFault(13, SelectorErrorCode(selector, external: false), "The IRET code segment's privilege is invalid.");
            if (newPrivilege > oldPrivilege)
            {
                returnPointer = ReadStack(width, (uint)(width * 3));
                ushort returnSelector = (ushort)ReadStack(width, (uint)(width * 4));
                returnStack = LoadProtectedDataSegment(Segment.Ss, returnSelector, newPrivilege);
            }
            target = MarkDescriptorAccessed(target, descriptorAddress);
        }

        uint writable = width == 2 ? WritableFlags16 : WritableFlags32 | Resume;
        if (CurrentPrivilegeLevel != 0)
            writable &= ~0x3000u; // IOPL can be written only by ring 0.
        if (CurrentPrivilegeLevel > ((EFlags >> 12) & 3))
            writable &= ~InterruptEnable;

        if (newPrivilege > oldPrivilege)
        {
            Ss = returnStack;
            SetStackOffset(returnPointer);
            Es = InvalidateOuterSegment(Es, newPrivilege);
            Ds = InvalidateOuterSegment(Ds, newPrivilege);
            Fs = InvalidateOuterSegment(Fs, newPrivilege);
            Gs = InvalidateOuterSegment(Gs, newPrivilege);
        }
        else
        {
            AdvanceStack((uint)(width * 3));
        }
        Cs = target;
        EFlags = (EFlags & ~writable) | (restoredFlags & writable);
        return offset;
    }

    private SegmentState ReadInterruptCode(ushort selector, uint offset, out uint descriptorAddress, bool external = false)
    {
        uint error = SelectorErrorCode(selector, external);
        if (!TryFindSegmentDescriptor(selector, globalOnly: false, out descriptorAddress))
            throw new CpuFault(13, error, "The interrupt code selector is invalid.");
        SegmentState code = DecodeDescriptor(selector, ReadDescriptorValue(descriptorAddress));
        if ((code.Attributes & 0x18) != 0x18)
            throw new CpuFault(13, error, "The interrupt selector does not name a code segment.");
        if ((code.Attributes & 0x80) == 0)
            throw new CpuFault(11, error, "The interrupt code segment is not present.");
        RequireSegmentRange(code.Limit, offset, 1);
        return code;
    }

    private (SegmentState Stack, uint Pointer) ReadInterruptStack(int privilege, bool external)
    {
        int type = TaskRegister.Attributes & 0x9f;
        uint error = SelectorErrorCode(TaskRegister.Selector, external);
        if ((TaskRegister.Selector & ~3) == 0 || type is not (0x83 or 0x8b))
            throw new CpuFault(10, error, "The interrupt task-state segment is invalid.");

        int pointerBytes = type == 0x8b ? 4 : 2;
        uint offset = (uint)(pointerBytes + privilege * pointerBytes * 2);
        if (offset + (uint)pointerBytes + 1 > TaskRegister.Limit)
            throw new CpuFault(10, error, "The interrupt stack pointer exceeds the TSS limit.");
        uint address = unchecked(TaskRegister.Base + offset);
        uint pointer = ReadLinear(address, pointerBytes, supervisor: true);
        ushort selector = (ushort)ReadLinear(unchecked(address + (uint)pointerBytes), 2, supervisor: true);
        return (LoadProtectedDataSegment(Segment.Ss, selector, privilege, invalidVector: 10, external: external), pointer);
    }

    private uint PushInterruptFrame(SegmentState stack, uint pointer, int width, bool supervisor,
        ReadOnlySpan<uint> values, bool observeData = false)
    {
        Span<uint> addresses = stackalloc uint[values.Length];
        bool stack32 = (stack.Attributes & 0x4000) != 0;
        uint offset = stack32 ? pointer : (ushort)pointer;
        for (int i = 0; i < values.Length; i++)
        {
            offset = unchecked(offset - (uint)width);
            if (!stack32)
                offset = (ushort)offset;
            addresses[i] = ResolveSegmentAddress(stack, offset, width, write: true, stack: true);
            if ((Cr0 & PagingEnable) != 0)
            {
                WalkPages(addresses[i], write: true, supervisor);
                uint end = unchecked(addresses[i] + (uint)width - 1);
                if ((addresses[i] ^ end) > PageMask)
                    WalkPages(end, write: true, supervisor);
            }
        }

        for (int i = 0; i < values.Length; i++)
        {
            WriteLinear(addresses[i], width, values[i], supervisor);
            if (observeData && debugAccessEnabled)
                CheckAccessBreakpoints(addresses[i], width, write: true);
        }

        return stack32 ? offset : (pointer & 0xffff_0000) | offset;
    }

    private static SegmentState InvalidateOuterSegment(SegmentState segment, int privilege)
    {
        bool conformingCode = (segment.Attributes & 0x0c) == 0x0c;
        int descriptorPrivilege = (segment.Attributes >> 5) & 3;
        return !conformingCode && privilege > descriptorPrivilege ? default : segment;
    }
}
