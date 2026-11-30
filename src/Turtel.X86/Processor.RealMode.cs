namespace Turtel.X86;

public sealed partial class Processor
{
    /// <summary>Executes the implemented instruction subset in real mode.</summary>
    public void Step()
    {
        if ((Cr0 & 1) != 0)
            throw new NotSupportedException("Protected-mode execution is not implemented.");

        uint next = Eip;
        int operandBytes = 2;
        bool address32 = false;
        Segment segmentOverride = Segment.Default;
        byte opcode;
        while (true)
        {
            opcode = Fetch(ref next);
            switch (opcode)
            {
                case 0x66: operandBytes = 4; continue;
                case 0x67: address32 = true; continue;
                case 0x26: segmentOverride = Segment.Es; continue;
                case 0x2e: segmentOverride = Segment.Cs; continue;
                case 0x36: segmentOverride = Segment.Ss; continue;
                case 0x3e: segmentOverride = Segment.Ds; continue;
                case 0x64: segmentOverride = Segment.Fs; continue;
                case 0x65: segmentOverride = Segment.Gs; continue;
            }

            break;
        }

        switch (opcode)
        {
            case 0x90: // NOP
                break;
            case >= 0xb0 and <= 0xbf: // MOV reg, immediate
                int bytes = opcode < 0xb8 ? 1 : operandBytes;
                WriteRegister(opcode & 7, bytes, FetchImmediate(ref next, bytes));
                break;
            case >= 0x88 and <= 0x8b: // MOV r/m, reg or MOV reg, r/m
                MoveRegisterOrMemory(opcode, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0xea: // JMP far immediate
                uint offset = FetchImmediate(ref next, operandBytes);
                ushort selector = (ushort)FetchImmediate(ref next, 2);
                RequireSegmentRange(0xffff, offset, 1);
                Cs = new SegmentState(selector, (uint)selector << 4, 0xffff, 0x9b);
                next = offset;
                break;
            default:
                throw new NotSupportedException($"Opcode {opcode:X2} at {Cs.Selector:X4}:{Eip:X8} is not implemented.");
        }

        Eip = next;
    }

    private void MoveRegisterOrMemory(byte opcode, int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        int bytes = (opcode & 1) == 0 ? 1 : operandBytes;
        byte modRm = Fetch(ref next);
        int register = (modRm >> 3) & 7;
        int rm = modRm & 7;
        int mode = modRm >> 6;
        bool toRegister = (opcode & 2) != 0;
        if (mode == 3)
        {
            int source = toRegister ? rm : register;
            int destination = toRegister ? register : rm;
            WriteRegister(destination, bytes, ReadRegister(source, bytes));
            return;
        }

        (uint offset, Segment defaultSegment) = address32
            ? DecodeAddress32(mode, rm, ref next)
            : DecodeAddress16(mode, rm, ref next);
        SegmentState segment = GetSegment(segmentOverride == Segment.Default ? defaultSegment : segmentOverride);
        RequireSegmentRange(segment.Limit, offset, bytes);
        uint linear = unchecked(segment.Base + offset);
        if (toRegister)
        {
            uint value = 0;
            for (int i = 0; i < bytes; i++)
                value |= (uint)memory.ReadByte(unchecked(linear + (uint)i)) << (8 * i);
            WriteRegister(register, bytes, value);
        }
        else
        {
            uint value = ReadRegister(register, bytes);
            for (int i = 0; i < bytes; i++)
                memory.WriteByte(unchecked(linear + (uint)i), (byte)(value >> (8 * i)));
        }
    }

    private byte Fetch(ref uint offset)
    {
        if (offset - Eip >= 15)
            throw new NotSupportedException("Delivery of an instruction-length fault is not implemented.");

        RequireSegmentRange(Cs.Limit, offset, 1);
        byte value = memory.ReadByte(unchecked(Cs.Base + offset));
        offset++;
        return value;
    }

    private uint FetchImmediate(ref uint offset, int bytes)
    {
        uint immediate = 0;
        for (int i = 0; i < bytes; i++)
            immediate |= (uint)Fetch(ref offset) << (8 * i);
        return immediate;
    }

    private static void RequireSegmentRange(uint limit, uint offset, int bytes)
    {
        if ((ulong)offset + (uint)bytes - 1 > limit)
            throw new NotSupportedException("Delivery of a segment-limit fault is not implemented.");
    }
}
