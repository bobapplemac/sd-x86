namespace Turtel.X86;

public sealed partial class Processor
{
    private enum RepeatPrefix
    {
        None, Equal, NotEqual
    }

    private readonly record struct PendingString(byte Opcode, int OperandBytes, bool Address32,
        Segment SegmentOverride, RepeatPrefix Prefix, uint EndAddress, uint StartingFlags);

    private PendingString? pendingString;

    private void ContinueString(PendingString started)
    {
        uint next = started.EndAddress;
        try
        {
            ExecuteString(started.Opcode, started.OperandBytes, started.Address32, started.SegmentOverride,
                started.Prefix, ref next);
        }
        catch (Exception error) when (error is CpuPageFault or NotSupportedException)
        {
            if ((started.Opcode & 0xfe) is 0xa6 or 0xae)
                EFlags = started.StartingFlags;
            pendingString = null;
            throw;
        }

        pendingString = next == Eip ? started : null;
        Eip = next;
    }

    private void ExecuteString(
        byte opcode, int operandBytes, bool address32, Segment segmentOverride, RepeatPrefix repeat, ref uint next)
    {
        bool repeated = repeat != RepeatPrefix.None;
        int addressBytes = address32 ? 4 : 2;
        uint remaining = repeated ? ReadRegister(1, addressBytes) : 1;
        if (remaining == 0)
            return;

        int bytes = (opcode & 1) == 0 ? 1 : operandBytes;
        int increment = (EFlags & Direction) == 0 ? bytes : -bytes;
        uint source = ReadRegister(6, addressBytes);
        uint destination = ReadRegister(7, addressBytes);
        Segment sourceSegment = segmentOverride == Segment.Default ? Segment.Ds : segmentOverride;
        Operand from = new(-1, sourceSegment, source);
        Operand to = new(-1, Segment.Es, destination);
        int operation = opcode & 0xfe;

        switch (operation)
        {
            case 0x6c: // INS
                RequireIoPrivilege((ushort)registers[2], bytes);
                uint input = ports?.Read((ushort)registers[2], bytes) ?? uint.MaxValue;
                WriteOperand(to, bytes, input);
                break;
            case 0x6e: // OUTS
                RequireIoPrivilege((ushort)registers[2], bytes);
                uint output = ReadOperand(from, bytes);
                ports?.Write((ushort)registers[2], bytes, output);
                break;
            case 0xa4: // MOVS
                WriteOperand(to, bytes, ReadOperand(from, bytes));
                break;
            case 0xa6: // CMPS
                CompareStringValues(bytes, ReadOperand(from, bytes), ReadOperand(to, bytes));
                break;
            case 0xaa: // STOS
                WriteOperand(to, bytes, ReadRegister(0, bytes));
                break;
            case 0xac: // LODS
                WriteRegister(0, bytes, ReadOperand(from, bytes));
                break;
            case 0xae: // SCAS
                CompareStringValues(bytes, ReadRegister(0, bytes), ReadOperand(to, bytes));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(opcode));
        }

        if (operation is 0x6e or 0xa4 or 0xa6 or 0xac)
            WriteRegister(6, addressBytes, unchecked(source + (uint)increment));
        if (operation is 0x6c or 0xa4 or 0xa6 or 0xaa or 0xae)
            WriteRegister(7, addressBytes, unchecked(destination + (uint)increment));

        if (!repeated)
            return;

        remaining--;
        WriteRegister(1, addressBytes, remaining);
        bool compare = operation is 0xa6 or 0xae;
        bool repeatCondition = !compare || ((EFlags & Zero) != 0) == (repeat == RepeatPrefix.Equal);
        // Keep the string restart address until the final element or termination condition.
        if (remaining != 0 && repeatCondition)
            next = Eip;
    }

    private void CompareStringValues(int bytes, uint left, uint right)
    {
        (_, uint flags) = CalculateArithmetic(ArithmeticOperation.Compare, bytes, left, right);
        EFlags = (EFlags & ~ArithmeticFlags) | flags;
    }
}
