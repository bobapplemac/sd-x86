namespace Turtel.X86;

public sealed partial class Processor
{
    private bool lockPrefix;

    private void RequireLockableMemory(Operand operand, bool modifiesDestination = true)
    {
        if (lockPrefix && (operand.IsRegister || !modifiesDestination))
            throw new NotSupportedException("Delivery of an invalid LOCK encoding fault is not implemented.");
    }

    private void Exchange(byte opcode, int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        int bytes = opcode == 0x86 ? 1 : operandBytes;
        int register = (modRm >> 3) & 7;
        Operand destination = DecodeOperand(modRm, address32, segmentOverride, ref next);
        RequireLockableMemory(destination);

        uint previous = ReadOperand(destination, bytes);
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
        uint previous = ReadOperand(destination, bytes);
        uint accumulator = ReadRegister(0, bytes);
        (_, uint flags) = CalculateArithmetic(ArithmeticOperation.Compare, bytes, accumulator, previous);

        if (accumulator == previous)
            WriteOperand(destination, bytes, ReadRegister(register, bytes));
        else
        {
            // A failed comparison still performs the destination write cycle.
            WriteOperand(destination, bytes, previous);
            WriteRegister(0, bytes, previous);
        }
        EFlags = (EFlags & ~ArithmeticFlags) | flags;
    }

    private void CompareExchange8(bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        Operand destination = DecodeOperand(modRm, address32, segmentOverride, ref next);
        if (destination.IsRegister || (modRm & 0x38) != 0x08)
            throw new NotSupportedException("Delivery of an invalid CMPXCHG8B encoding fault is not implemented.");

        uint address = ResolveOperandAddress(destination, 8, write: true);
        ulong previous = ReadLinearValue(address, 8);
        ulong accumulator = registers[0] | ((ulong)registers[2] << 32);
        if (previous == accumulator)
        {
            ulong replacement = registers[3] | ((ulong)registers[1] << 32);
            WriteLinear(address, 8, replacement);
            EFlags |= Zero;
        }
        else
        {
            WriteLinear(address, 8, previous);
            registers[0] = (uint)previous;
            registers[2] = (uint)(previous >> 32);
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
        uint previous = ReadOperand(destination, bytes);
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
