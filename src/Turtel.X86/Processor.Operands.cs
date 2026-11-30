namespace Turtel.X86;

public sealed partial class Processor
{
    private enum Segment
    {
        Default, Es, Cs, Ss, Ds, Fs, Gs
    }

    private SegmentState GetSegment(Segment segment) => segment switch
    {
        Segment.Es => Es,
        Segment.Cs => Cs,
        Segment.Ss => Ss,
        Segment.Ds => Ds,
        Segment.Fs => Fs,
        Segment.Gs => Gs,
        _ => throw new ArgumentOutOfRangeException(nameof(segment))
    };

    private uint ReadRegister(int index, int bytes)
    {
        if (bytes == 1)
            return (byte)(registers[index & 3] >> (index < 4 ? 0 : 8));
        if (bytes == 2)
            return (ushort)registers[index];
        return registers[index];
    }

    private void WriteRegister(int index, int bytes, uint value)
    {
        if (bytes == 1)
        {
            int shift = index < 4 ? 0 : 8;
            index &= 3;
            registers[index] = (registers[index] & ~(0xffu << shift)) | ((uint)(byte)value << shift);
        }
        else if (bytes == 2)
        {
            registers[index] = (registers[index] & 0xffff_0000) | (ushort)value;
        }
        else
        {
            registers[index] = value;
        }
    }

    private (uint Offset, Segment Segment) DecodeAddress16(int mode, int rm, ref uint next)
    {
        if (mode == 0 && rm == 6)
            return (FetchImmediate(ref next, 2), Segment.Ds);

        uint bx = registers[3];
        uint bp = registers[5];
        uint si = registers[6];
        uint di = registers[7];
        uint offset = rm switch
        {
            0 => bx + si,
            1 => bx + di,
            2 => bp + si,
            3 => bp + di,
            4 => si,
            5 => di,
            6 => bp,
            7 => bx,
            _ => throw new ArgumentOutOfRangeException(nameof(rm))
        };

        Segment segment = rm is 2 or 3 or 6 ? Segment.Ss : Segment.Ds;
        uint displacement = FetchDisplacement(mode, 2, ref next);
        return ((ushort)(offset + displacement), segment);
    }

    private (uint Offset, Segment Segment) DecodeAddress32(int mode, int rm, ref uint next)
    {
        int baseRegister = rm;
        uint indexOffset = 0;
        if (rm == 4)
        {
            byte sib = Fetch(ref next);
            baseRegister = sib & 7;
            int indexRegister = (sib >> 3) & 7;
            if (indexRegister != 4)
                indexOffset = registers[indexRegister] << (sib >> 6);
        }

        if (mode == 0 && baseRegister == 5)
            return (unchecked(FetchImmediate(ref next, 4) + indexOffset), Segment.Ds);

        Segment segment = baseRegister is 4 or 5 ? Segment.Ss : Segment.Ds;
        uint displacement = FetchDisplacement(mode, 4, ref next);
        return (unchecked(registers[baseRegister] + indexOffset + displacement), segment);
    }

    private uint FetchDisplacement(int mode, int bytes, ref uint next) => mode switch
    {
        0 => 0,
        1 => unchecked((uint)(sbyte)Fetch(ref next)),
        2 => FetchImmediate(ref next, bytes),
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };
}
