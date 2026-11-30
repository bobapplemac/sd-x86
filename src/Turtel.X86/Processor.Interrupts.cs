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
        uint low = ReadLinear(gateAddress, 4);
        uint high = ReadLinear(unchecked(gateAddress + 4), 4);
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
        ushort codeSelector = (ushort)((low >> 16) & ~3u); // The gate selector RPL is ignored.
        SegmentState target = LoadProtectedCodeSegment(codeSelector, offset);

        Push(EFlags, width);
        Push(Cs.Selector, width);
        Push(returnAddress, width);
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

        SegmentState target;
        if ((Cr0 & ProtectionEnable) == 0)
        {
            RequireSegmentRange(0xffff, offset, 1);
            target = new SegmentState(selector, (uint)selector << 4, 0xffff, 0x9b);
        }
        else
        {
            if ((selector & 3) != CurrentPrivilegeLevel)
                throw new NotSupportedException("IRET privilege changes are not implemented.");
            target = LoadProtectedCodeSegment(selector, offset);
        }

        uint writable = width == 2 ? WritableFlags16 : WritableFlags32 | Resume;
        if (CurrentPrivilegeLevel != 0)
            writable &= ~0x3000u; // IOPL can be written only by ring 0.
        if (CurrentPrivilegeLevel > ((EFlags >> 12) & 3))
            writable &= ~InterruptEnable;

        AdvanceStack((uint)(width * 3));
        Cs = target;
        EFlags = (EFlags & ~writable) | (restoredFlags & writable);
        return offset;
    }
}
