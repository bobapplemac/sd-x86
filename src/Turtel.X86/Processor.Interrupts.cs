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

    public bool Halted { get; private set; }
    public bool CanAcceptMaskableInterrupt => (EFlags & InterruptEnable) != 0 && interruptInhibition == 0;

    public bool DeliverMaskableInterrupt(byte vector)
    {
        if (!CanAcceptMaskableInterrupt)
            return false;

        Eip = EnterInterrupt(vector, Eip, software: false);
        Halted = false;
        pendingString = null;
        return true;
    }

    private void ChangeInterruptFlag(bool enable)
    {
        if (CurrentPrivilegeLevel > ((EFlags >> 12) & 3))
            throw new NotSupportedException("Delivery of an interrupt-flag privilege fault is not implemented.");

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

    private uint EnterInterrupt(byte vector, uint returnAddress, bool software)
    {
        if ((Cr0 & ProtectionEnable) == 0)
        {
            uint vectorOffset = (uint)vector * 4;
            RequireSegmentRange(Idtr.Limit, vectorOffset, 4);
            uint entry = ReadLinear(unchecked(Idtr.Base + vectorOffset), 4);
            Push(EFlags, 2);
            Push(Cs.Selector, 2);
            Push(returnAddress, 2);
            EFlags &= ~(InterruptEnable | Trap | AlignmentCheck | Resume);
            ushort selector = (ushort)(entry >> 16);
            Cs = new SegmentState(selector, (uint)selector << 4, 0xffff, 0x9b);
            interruptInhibition = 0;
            return (ushort)entry;
        }

        uint gateOffset = (uint)vector * 8;
        RequireSegmentRange(Idtr.Limit, gateOffset, 8);
        uint gateAddress = unchecked(Idtr.Base + gateOffset);
        uint low = ReadLinear(gateAddress, 4, supervisor: true);
        uint high = ReadLinear(unchecked(gateAddress + 4), 4, supervisor: true);
        int descriptor = (int)(high >> 8) & 0xff;
        int type = descriptor & 0x1f;
        if ((descriptor & 0x80) == 0 || type is not (0x6 or 0x7 or 0xe or 0xf))
            throw new NotSupportedException("Only present interrupt and trap gates are implemented.");
        if (software && CurrentPrivilegeLevel > ((descriptor >> 5) & 3))
            throw new NotSupportedException("Delivery of a software-interrupt privilege fault is not implemented.");

        int width = (type & 8) != 0 ? 4 : 2;
        uint offset = low & 0xffff;
        if (width == 4)
            offset |= high & 0xffff_0000;
        ushort codeSelector = (ushort)(low >> 16);
        int oldPrivilege = CurrentPrivilegeLevel;
        SegmentState target = ReadInterruptCode(codeSelector, offset, out uint descriptorAddress);
        int descriptorPrivilege = (target.Attributes >> 5) & 3;
        if (descriptorPrivilege > oldPrivilege)
            throw new NotSupportedException("Delivery of a gate code-privilege fault is not implemented.");

        int privilege = (target.Attributes & 4) != 0 ? oldPrivilege : descriptorPrivilege;
        target = MarkDescriptorAccessed(target, descriptorAddress) with { Selector = (ushort)((codeSelector & ~3) | privilege) };
        if (privilege < oldPrivilege)
        {
            (SegmentState stack, uint pointer) = ReadInterruptStack(privilege);
            pointer = PushInterruptFrame(stack, pointer, width, supervisor: true,
                [Ss.Selector, registers[4], EFlags, Cs.Selector, returnAddress]);
            Ss = stack;
            registers[4] = pointer;
        }
        else
        {
            registers[4] = PushInterruptFrame(Ss, registers[4], width, supervisor: false,
                [EFlags, Cs.Selector, returnAddress]);
        }
        Cs = target;
        EFlags &= ~(Trap | NestedTask | Resume | Virtual8086);
        if ((type & 1) == 0)
            EFlags &= ~InterruptEnable;
        interruptInhibition = 0;
        return offset;
    }

    private uint ReturnFromInterrupt(int width)
    {
        if ((EFlags & NestedTask) != 0 && (Cr0 & ProtectionEnable) != 0)
            throw new NotSupportedException("IRET task return is not implemented.");

        uint offset = ReadStack(width);
        ushort selector = (ushort)ReadStack(width, (uint)width);
        uint restoredFlags = ReadStack(width, (uint)(width * 2));
        if ((restoredFlags & (Trap | Virtual8086)) != 0)
            throw new NotSupportedException("Single-step and virtual-8086 returns are not implemented.");

        int oldPrivilege = CurrentPrivilegeLevel;
        int newPrivilege = oldPrivilege;
        SegmentState target;
        SegmentState returnStack = default;
        uint returnPointer = 0;
        if ((Cr0 & ProtectionEnable) == 0)
        {
            RequireSegmentRange(0xffff, offset, 1);
            target = new SegmentState(selector, (uint)selector << 4, 0xffff, 0x9b);
        }
        else
        {
            newPrivilege = selector & 3;
            target = ReadInterruptCode(selector, offset, out uint descriptorAddress);
            int descriptorPrivilege = (target.Attributes >> 5) & 3;
            bool conforming = (target.Attributes & 4) != 0;
            if (newPrivilege < oldPrivilege || (conforming ? descriptorPrivilege > newPrivilege : descriptorPrivilege != newPrivilege))
                throw new NotSupportedException("Delivery of an IRET code-privilege fault is not implemented.");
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

    private SegmentState ReadInterruptCode(ushort selector, uint offset, out uint descriptorAddress)
    {
        SegmentState code = ReadSegmentDescriptor(selector, out descriptorAddress);
        if ((code.Attributes & 0x98) != 0x98)
            throw new NotSupportedException("Delivery of a fault for an invalid interrupt code descriptor is not implemented.");
        RequireSegmentRange(code.Limit, offset, 1);
        return code;
    }

    private (SegmentState Stack, uint Pointer) ReadInterruptStack(int privilege)
    {
        int type = TaskRegister.Attributes & 0x9f;
        if ((TaskRegister.Selector & ~3) == 0 || type is not (0x83 or 0x8b))
            throw new NotSupportedException("Delivery of a fault for an invalid interrupt TSS is not implemented.");

        int pointerBytes = type == 0x8b ? 4 : 2;
        uint offset = (uint)(pointerBytes + privilege * pointerBytes * 2);
        RequireSegmentRange(TaskRegister.Limit, offset, pointerBytes + 2);
        uint address = unchecked(TaskRegister.Base + offset);
        uint pointer = ReadLinear(address, pointerBytes, supervisor: true);
        ushort selector = (ushort)ReadLinear(unchecked(address + (uint)pointerBytes), 2, supervisor: true);
        return (LoadProtectedDataSegment(Segment.Ss, selector, privilege), pointer);
    }

    private uint PushInterruptFrame(SegmentState stack, uint pointer, int width, bool supervisor, ReadOnlySpan<uint> values)
    {
        Span<uint> addresses = stackalloc uint[values.Length];
        bool stack32 = (stack.Attributes & 0x4000) != 0;
        uint offset = stack32 ? pointer : (ushort)pointer;
        for (int i = 0; i < values.Length; i++)
        {
            offset = unchecked(offset - (uint)width);
            if (!stack32)
                offset = (ushort)offset;
            addresses[i] = ResolveSegmentAddress(stack, offset, width, write: true);
            if ((Cr0 & PagingEnable) != 0)
            {
                WalkPages(addresses[i], write: true, supervisor);
                uint end = unchecked(addresses[i] + (uint)width - 1);
                if ((addresses[i] ^ end) > PageMask)
                    WalkPages(end, write: true, supervisor);
            }
        }

        for (int i = 0; i < values.Length; i++)
            WriteLinear(addresses[i], width, values[i], supervisor);

        return stack32 ? offset : (pointer & 0xffff_0000) | offset;
    }

    private static SegmentState InvalidateOuterSegment(SegmentState segment, int privilege)
    {
        bool conformingCode = (segment.Attributes & 0x0c) == 0x0c;
        int descriptorPrivilege = (segment.Attributes >> 5) & 3;
        return !conformingCode && privilege > descriptorPrivilege ? default : segment;
    }
}
