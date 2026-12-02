namespace Turtel.X86;

public sealed partial class Processor
{
    private enum RepeatPrefix
    {
        None, Equal, NotEqual
    }

    private readonly record struct PendingString(byte Opcode, int OperandBytes, bool Address32,
        Segment SegmentOverride, RepeatPrefix Prefix, uint EndAddress, uint StartingFlags);

    // Reuse the decoded prefix and widths while EIP stays at the REP instruction.
    // Interrupt and fault delivery discard this continuation so a restart fetches guest code again.
    private PendingString? pendingString;

    private void ContinueString(PendingString started)
    {
        uint next = started.EndAddress;
        try
        {
            ExecuteString(started.Opcode, started.OperandBytes, started.Address32, started.SegmentOverride,
                started.Prefix, ref next);
        }
        catch (CpuFault)
        {
            if ((started.Opcode & 0xfe) is 0xa6 or 0xae)
                EFlags = started.StartingFlags;
            pendingString = null;
            throw;
        }

        if (next == Eip)
        {
            pendingString ??= started;
        }
        else
        {
            pendingString = null;
            Eip = next;
        }
    }

    private void ExecuteString(
        byte opcode, int operandBytes, bool address32, Segment segmentOverride, RepeatPrefix repeat, ref uint next)
    {
        bool repeated = repeat != RepeatPrefix.None;
        int addressBytes = address32 ? 4 : 2;
        uint remaining = repeated ? ReadRegister(EcxRegister, addressBytes) : 1;
        if (remaining == 0)
            return;

        int bytes = (opcode & 1) == 0 ? 1 : operandBytes;
        int increment = (EFlags & Direction) == 0 ? bytes : -bytes;
        uint source = ReadRegister(EsiRegister, addressBytes);
        uint destination = ReadRegister(EdiRegister, addressBytes);
        Segment sourceSegment = segmentOverride == Segment.Default ? Segment.Ds : segmentOverride;
        int operation = opcode & 0xfe;

        switch (operation)
        {
            case 0x6c: // INS
                RequireIoPrivilege((ushort)registers[EdxRegister], bytes);
                uint input = ReadPort((ushort)registers[EdxRegister], bytes);
                WriteStringDestination(destination, bytes, input);
                break;
            case 0x6e: // OUTS
                RequireIoPrivilege((ushort)registers[EdxRegister], bytes);
                uint output = ReadStringMemory(sourceSegment, source, bytes);
                WritePort((ushort)registers[EdxRegister], bytes, output);
                break;
            case 0xa4: // MOVS
                WriteStringDestination(destination, bytes, ReadStringMemory(sourceSegment, source, bytes));
                break;
            case 0xa6: // CMPS
                CompareStringValues(bytes, ReadStringMemory(sourceSegment, source, bytes),
                    ReadStringMemory(Segment.Es, destination, bytes));
                break;
            case 0xaa: // STOS
                WriteStringDestination(destination, bytes, ReadRegister(EaxRegister, bytes));
                break;
            case 0xac: // LODS
                WriteRegister(EaxRegister, bytes, ReadStringMemory(sourceSegment, source, bytes));
                break;
            case 0xae: // SCAS
                CompareStringValues(bytes, ReadRegister(EaxRegister, bytes), ReadStringMemory(Segment.Es, destination, bytes));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(opcode));
        }

        if (operation is 0x6e or 0xa4 or 0xa6 or 0xac)
            WriteRegister(EsiRegister, addressBytes, unchecked(source + (uint)increment));
        if (operation is 0x6c or 0xa4 or 0xa6 or 0xaa or 0xae)
            WriteRegister(EdiRegister, addressBytes, unchecked(destination + (uint)increment));

        if (!repeated)
            return;

        remaining--;
        WriteRegister(EcxRegister, addressBytes, remaining);
        bool compare = operation is 0xa6 or 0xae;
        bool repeatCondition = !compare || ((EFlags & Zero) != 0) == (repeat == RepeatPrefix.Equal);
        // Keep the string restart address until the final element or termination condition.
        if (remaining != 0 && repeatCondition)
            next = Eip;
    }

    private uint ReadStringMemory(Segment segment, uint offset, int bytes) =>
        ReadData(ResolveSegmentLinearAddress(GetSegment(segment), offset, bytes, write: false, stack: segment == Segment.Ss), bytes);

    private void WriteStringDestination(uint offset, int bytes, uint value) =>
        WriteData(ResolveSegmentLinearAddress(Es, offset, bytes, write: true, stack: false), bytes, value);

    private void CompareStringValues(int bytes, uint left, uint right)
    {
        (_, uint flags) = CalculateArithmetic(ArithmeticOperation.Compare, bytes, left, right);
        EFlags = (EFlags & ~ArithmeticFlags) | flags;
    }
}
