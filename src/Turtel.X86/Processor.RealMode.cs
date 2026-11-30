namespace Turtel.X86;

public sealed partial class Processor
{
    /// <summary>Executes the reset-path instruction subset in 16-bit real mode.</summary>
    public void Step()
    {
        if ((Cr0 & 1) != 0)
            throw new NotSupportedException("Protected-mode execution is not implemented.");

        uint next = Eip;
        byte opcode = Fetch(ref next);
        switch (opcode)
        {
            case 0x90: // NOP
                break;
            case >= 0xb8 and <= 0xbf: // MOV r16, imm16
                ushort immediate = FetchWord(ref next);
                int register = opcode - 0xb8;
                registers[register] = (registers[register] & 0xffff_0000) | immediate;
                break;
            case 0xea: // JMP ptr16:16
                ushort offset = FetchWord(ref next);
                ushort selector = FetchWord(ref next);
                Cs = new SegmentState(selector, (uint)selector << 4, 0xffff, 0x9b);
                next = offset;
                break;
            default:
                throw new NotSupportedException($"Opcode {opcode:X2} at {Cs.Selector:X4}:{Eip:X8} is not implemented.");
        }

        Eip = next;
    }

    private byte Fetch(ref uint offset)
    {
        if (offset > Cs.Limit)
            throw new NotSupportedException("Delivery of an instruction fetch segment-limit fault is not implemented.");

        byte value = memory.ReadByte(unchecked(Cs.Base + offset));
        offset++;
        return value;
    }

    private ushort FetchWord(ref uint offset)
    {
        byte low = Fetch(ref offset);
        byte high = Fetch(ref offset);
        return (ushort)(low | (high << 8));
    }
}
