namespace Turtel.X86;

public sealed partial class Processor
{
    private void ExecuteTwoByteOpcode(int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        byte opcode = Fetch(ref next);
        switch (opcode)
        {
            case 0x01:
                byte modRm = Fetch(ref next);
                int operation = (modRm >> 3) & 7;
                Operand operand = DecodeOperand(modRm, address32, segmentOverride, ref next);
                if (!operand.IsRegister && operation is 2 or 3)
                {
                    uint address = ResolveOperandAddress(operand, 6, write: false);
                    ushort limit = (ushort)ReadLinear(address, 2);
                    uint tableBase = ReadLinear(unchecked(address + 2), 4);
                    if (operandBytes == 2)
                        tableBase &= 0x00ff_ffff;
                    if (operation == 2)
                        Gdtr = new DescriptorTable(tableBase, limit);
                    else
                        Idtr = new DescriptorTable(tableBase, limit);
                    break;
                }

                throw new NotSupportedException($"0F 01 /{operation} at {Cs.Selector:X4}:{Eip:X8} is not implemented.");
            case >= 0x40 and <= 0x4f: // CMOVcc
                byte cmovModRm = Fetch(ref next);
                Operand cmovSource = DecodeOperand(cmovModRm, address32, segmentOverride, ref next);
                uint conditional = ReadOperand(cmovSource, operandBytes);
                if (BranchCondition(opcode & 15))
                    WriteRegister((cmovModRm >> 3) & 7, operandBytes, conditional);
                break;
            case >= 0x80 and <= 0x8f:
                ConditionalJump(opcode & 15, operandBytes, operandBytes, ref next);
                break;
            case >= 0x90 and <= 0x9f: // SETcc
                Operand setTarget = DecodeOperand(Fetch(ref next), address32, segmentOverride, ref next);
                WriteOperand(setTarget, 1, BranchCondition(opcode & 15) ? 1u : 0);
                break;
            case 0xa2: // CPUID
                IdentifyProcessor();
                break;
            case 0xaf: // IMUL r, r/m
                ExecuteSignedMultiply(opcode, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0xb6 or 0xb7 or 0xbe or 0xbf: // MOVZX, MOVSX
                byte moveModRm = Fetch(ref next);
                int sourceBytes = (opcode & 1) == 0 ? 1 : 2;
                if (sourceBytes == operandBytes)
                    throw new NotSupportedException("An extending move with equal operand widths is not implemented.");

                Operand moveSource = DecodeOperand(moveModRm, address32, segmentOverride, ref next);
                uint value = ReadOperand(moveSource, sourceBytes);
                if ((opcode & 8) != 0)
                    value = unchecked((uint)SignExtend(value, sourceBytes));
                WriteRegister((moveModRm >> 3) & 7, operandBytes, value);
                break;
            default:
                throw new NotSupportedException($"Opcode 0F {opcode:X2} at {Cs.Selector:X4}:{Eip:X8} is not implemented.");
        }
    }

    private void MoveToSegment(bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        Segment destination = ((modRm >> 3) & 7) switch
        {
            0 => Segment.Es,
            2 => Segment.Ss,
            3 => Segment.Ds,
            4 => Segment.Fs,
            5 => Segment.Gs,
            _ => throw new NotSupportedException("Delivery of an invalid segment-register encoding fault is not implemented.")
        };
        Operand operand = DecodeOperand(modRm, address32, segmentOverride, ref next);
        ushort selector = (ushort)ReadOperand(operand, 2);
        SegmentState state = (Cr0 & ProtectionEnable) == 0
            ? GetSegment(destination) with { Selector = selector, Base = (uint)selector << 4 }
            : LoadRingZeroDataSegment(destination, selector);

        switch (destination)
        {
            case Segment.Es: Es = state; break;
            case Segment.Ss: Ss = state; break;
            case Segment.Ds: Ds = state; break;
            case Segment.Fs: Fs = state; break;
            case Segment.Gs: Gs = state; break;
        }
    }

    private SegmentState LoadRingZeroDataSegment(Segment destination, ushort selector)
    {
        if (destination != Segment.Ss && (selector & ~3) == 0)
            return new SegmentState(selector, 0, 0, 0);

        // The current protected-mode interpreter runs at ring 0 with a GDT.
        if (selector == 0 || (selector & 7) != 0 || (uint)selector + 7 > Gdtr.Limit)
            throw new NotSupportedException("Delivery of a segment selector fault is not implemented.");

        uint address = unchecked(Gdtr.Base + selector);
        ulong descriptor = ReadLinear(address, 4) | ((ulong)ReadLinear(unchecked(address + 4), 4) << 32);
        SegmentState segment = DecodeDescriptor(selector, descriptor);
        if ((segment.Attributes & 0xfc) != 0x90 || (destination == Segment.Ss && (segment.Attributes & 2) == 0))
            throw new NotSupportedException("Only ring-0 normal data segment loads are implemented.");

        if ((segment.Attributes & 1) == 0)
            memory.WriteByte(unchecked(address + 5), (byte)(segment.Attributes | 1));
        return segment with { Attributes = (ushort)(segment.Attributes | 1) };
    }
}
