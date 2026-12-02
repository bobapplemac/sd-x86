namespace Turtel.X86;

public sealed partial class Processor
{
    private bool lockPrefix;

    private void RequireLockableMemory(Operand operand, bool modifiesDestination = true)
    {
        if (lockPrefix && (operand.IsRegister || !modifiesDestination))
            throw new CpuFault(6, null, "Invalid LOCK encoding.");
    }

    private void Exchange(byte opcode, int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        int bytes = opcode == 0x86 ? 1 : operandBytes;
        int register = (modRm >> 3) & 7;
        Operand destination = DecodeOperand(modRm, address32, segmentOverride, ref next);
        RequireLockableMemory(destination);

        uint previous = ReadOperand(destination, bytes, writeIntent: true);
        WriteOperand(destination, bytes, ReadRegister(register, bytes));
        WriteRegister(register, bytes, previous);
    }

    private void CompareExchange(byte opcode, int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        int bytes = opcode == 0xb0 ? 1 : operandBytes;
        int register = (modRm >> 3) & 7;
        Operand destination = DecodeOperand(modRm, address32, segmentOverride, ref next);
        RequireLockableMemory(destination);
        uint previous = ReadOperand(destination, bytes, writeIntent: true);
        uint accumulator = ReadRegister(EaxRegister, bytes);
        (_, uint flags) = CalculateArithmetic(ArithmeticOperation.Compare, bytes, accumulator, previous);

        if (accumulator == previous)
            WriteOperand(destination, bytes, ReadRegister(register, bytes));
        else
        {
            // A failed comparison still performs the destination write cycle.
            WriteOperand(destination, bytes, previous);
            WriteRegister(EaxRegister, bytes, previous);
        }
        EFlags = (EFlags & ~ArithmeticFlags) | flags;
    }

    private void CompareExchange8(bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        Operand destination = DecodeOperand(modRm, address32, segmentOverride, ref next);
        if (destination.IsRegister || (modRm & 0x38) != 0x08)
            throw new CpuFault(6, null, "CMPXCHG8B needs the /1 memory encoding.");

        uint address = ResolveOperandLinearAddress(destination, 8, write: true);
        ulong previous = ReadDataValue(address, 8, writeIntent: true);
        ulong accumulator = registers[EaxRegister] | ((ulong)registers[EdxRegister] << 32);
        if (previous == accumulator)
        {
            ulong replacement = registers[EbxRegister] | ((ulong)registers[EcxRegister] << 32);
            WriteData(address, 8, replacement);
            EFlags |= Zero;
        }
        else
        {
            WriteData(address, 8, previous);
            registers[EaxRegister] = (uint)previous;
            registers[EdxRegister] = (uint)(previous >> 32);
            EFlags &= ~Zero;
        }
    }

    private void ExchangeAdd(byte opcode, int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        int bytes = opcode == 0xc0 ? 1 : operandBytes;
        int register = (modRm >> 3) & 7;
        Operand destination = DecodeOperand(modRm, address32, segmentOverride, ref next);
        RequireLockableMemory(destination);
        uint previous = ReadOperand(destination, bytes, writeIntent: true);
        (uint result, uint flags) = CalculateArithmetic(ArithmeticOperation.Add, bytes, previous, ReadRegister(register, bytes));
        if (destination.IsRegister)
        {
            WriteRegister(register, bytes, previous);
            WriteOperand(destination, bytes, result);
        }
        else
        {
            WriteOperand(destination, bytes, result);
            WriteRegister(register, bytes, previous);
        }
        EFlags = (EFlags & ~ArithmeticFlags) | flags;
    }
}
