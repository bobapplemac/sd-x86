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

    private readonly record struct Operand(int Register, Segment Segment = Segment.Default, uint EffectiveOffset = 0)
    {
        public bool IsRegister => Register >= 0;
    }

    private Operand DecodeOperand(byte modRm, bool address32, Segment segmentOverride, ref uint next, uint stackBaseDelta = 0)
    {
        int mode = modRm >> 6;
        int rm = modRm & 7;
        if (mode == 3)
            return new Operand(rm);

        (uint offset, Segment defaultSegment) = address32
            ? DecodeAddress32(mode, rm, ref next, stackBaseDelta)
            : DecodeAddress16(mode, rm, ref next);
        Segment segment = segmentOverride == Segment.Default ? defaultSegment : segmentOverride;
        return new Operand(-1, segment, offset);
    }

    private uint ResolveOperandLinearAddress(Operand operand, int bytes, bool write) =>
        ResolveSegmentLinearAddress(GetSegment(operand.Segment), operand.EffectiveOffset, bytes, write, stack: operand.Segment == Segment.Ss);

    private uint ResolveSegmentLinearAddress(SegmentState segment, uint offset, int bytes, bool write, bool stack,
        uint limitErrorCode = 0)
    {
        byte faultVector = stack ? (byte)12 : (byte)13;
        if ((Cr0 & ProtectionEnable) != 0)
        {
            if ((segment.Attributes & 0x80) == 0)
                throw new CpuFault(faultVector, 0, "The segment is unusable.");
            if (!write && (segment.Attributes & 0x0a) == 0x08)
                throw new CpuFault(faultVector, 0, "The segment is execute-only.");
            if (write && ((segment.Attributes & 0x08) != 0 || (segment.Attributes & 0x02) == 0))
                throw new CpuFault(faultVector, 0, "The segment is not writable.");
        }
        bool expandDown = (Cr0 & ProtectionEnable) != 0 && (segment.Attributes & 0x0c) == 4;
        if (expandDown)
        {
            uint upperBound = (segment.Attributes & 0x4000) != 0 ? uint.MaxValue : ushort.MaxValue;
            if (offset <= segment.Limit)
                throw new CpuFault(faultVector, limitErrorCode, "The offset lies below the expand-down segment.");
            RequireSegmentRange(upperBound, offset, bytes, faultVector, limitErrorCode);
        }
        else
        {
            RequireSegmentRange(segment.Limit, offset, bytes, faultVector, limitErrorCode);
        }
        return unchecked(segment.Base + offset);
    }

    private uint ReadOperand(Operand operand, int bytes, bool writeIntent = false)
    {
        if (operand.IsRegister)
            return ReadRegister(operand.Register, bytes);

        // An RMW's read must already have write permission. Only the store makes the page dirty.
        uint linear = ResolveOperandLinearAddress(operand, bytes, write: writeIntent);
        return (uint)ReadDataValue(linear, bytes, writeIntent);
    }

    private void WriteOperand(Operand operand, int bytes, uint value)
    {
        if (operand.IsRegister)
        {
            WriteRegister(operand.Register, bytes, value);
            return;
        }

        uint linear = ResolveOperandLinearAddress(operand, bytes, write: true);
        WriteData(linear, bytes, value);
    }

    private uint ReadData(uint linear, int bytes) => (uint)ReadDataValue(linear, bytes);

    private ulong ReadDataValue(uint linear, int bytes, bool writeIntent = false)
    {
        CheckDataAlignment(linear, bytes, write: writeIntent);
        ulong value = ReadLinearValue(linear, bytes, writeIntent: writeIntent);
        if (debugAccessEnabled)
            CheckAccessBreakpoints(linear, bytes, write: false);
        return value;
    }

    private void WriteData(uint linear, int bytes, ulong value)
    {
        CheckDataAlignment(linear, bytes, write: true);
        WriteLinear(linear, bytes, value);
        if (debugAccessEnabled)
            CheckAccessBreakpoints(linear, bytes, write: true);
    }

    private void CheckDataAlignment(uint linear, int bytes, bool write, int boundary = 0, uint fieldOffset = 0)
    {
        const uint alignmentMask = 1 << 18; // CR0.AM
        if ((EFlags & AlignmentCheck) == 0 || (Cr0 & alignmentMask) == 0 || CurrentPrivilegeLevel != 3)
            return;
        if (boundary == 0)
            boundary = bytes switch { 2 or 4 or 8 => bytes, 10 => 8, _ => 1 };
        uint field = unchecked(linear + fieldOffset);
        if ((field & (uint)(boundary - 1)) == 0)
            return;

        // Paging violations take precedence over alignment checking.
        ProbeLinearRange(linear, bytes, write);
        throw new CpuFault(17, 0, "Unaligned data access with alignment checking enabled.");
    }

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

        uint bx = registers[EbxRegister];
        uint bp = registers[EbpRegister];
        uint si = registers[EsiRegister];
        uint di = registers[EdiRegister];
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

    private (uint Offset, Segment Segment) DecodeAddress32(int mode, int rm, ref uint next, uint stackBaseDelta)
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
        uint baseOffset = registers[baseRegister];
        if (baseRegister == 4)
            baseOffset = unchecked(baseOffset + stackBaseDelta);
        return (unchecked(baseOffset + indexOffset + displacement), segment);
    }

    private uint FetchDisplacement(int mode, int bytes, ref uint next) => mode switch
    {
        0 => 0,
        1 => unchecked((uint)(sbyte)Fetch(ref next)),
        2 => FetchImmediate(ref next, bytes),
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };
}
