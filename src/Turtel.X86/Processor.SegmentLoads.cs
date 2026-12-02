namespace Turtel.X86;

public sealed partial class Processor
{
    private void PopSegment(Segment destination, int bytes)
    {
        ushort selector = (ushort)ReadStack(bytes);
        SegmentState state = PrepareDataSegment(destination, selector);
        AdvanceStack((uint)bytes);
        SetDataSegment(destination, state);
    }

    private void LoadFarPointer(Segment segment, int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        Operand source = DecodeOperand(modRm, address32, segmentOverride, ref next);
        if (source.IsRegister)
            throw new CpuFault(6, null, "A far pointer load requires a memory operand.");

        uint address = ResolveOperandLinearAddress(source, operandBytes + 2, write: false);
        CheckDataAlignment(address, operandBytes + 2, write: false, boundary: operandBytes);
        uint offset = ReadData(address, operandBytes);
        ushort selector = (ushort)ReadData(unchecked(address + (uint)operandBytes), 2);
        SegmentState state = PrepareDataSegment(segment, selector);
        WriteRegister((modRm >> 3) & 7, operandBytes, offset);
        SetDataSegment(segment, state);
    }

    private SegmentState PrepareDataSegment(Segment destination, ushort selector)
    {
        if (InVirtual8086Mode)
            return Virtual8086Segment(selector);
        if ((Cr0 & ProtectionEnable) == 0)
            return GetSegment(destination) with { Selector = selector, Base = (uint)selector << 4 };
        return LoadProtectedDataSegment(destination, selector, CurrentPrivilegeLevel);
    }

    private void SetDataSegment(Segment destination, SegmentState state)
    {
        switch (destination)
        {
            case Segment.Es: Es = state; break;
            case Segment.Ss:
                Ss = state;
                interruptInhibition = stackSegmentInhibition = 2;
                break;
            case Segment.Ds: Ds = state; break;
            case Segment.Fs: Fs = state; break;
            case Segment.Gs: Gs = state; break;
            default: throw new ArgumentOutOfRangeException(nameof(destination));
        }
    }
}
