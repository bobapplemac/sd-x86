using System.Numerics;

namespace Turtel.X86;

public sealed partial class Processor
{
    private const uint Carry = 1 << 0;
    private const uint Parity = 1 << 2;
    private const uint AuxiliaryCarry = 1 << 4;
    private const uint Zero = 1 << 6;
    private const uint Sign = 1 << 7;
    private const uint Overflow = 1 << 11;
    private const uint ArithmeticFlags = Carry | Parity | AuxiliaryCarry | Zero | Sign | Overflow;

    private enum ArithmeticOperation
    {
        Add, Or, AddWithCarry, SubtractWithBorrow, And, Subtract, Xor, Compare, Test
    }

    private void ExecuteArithmetic(byte opcode, int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        int bytes = (opcode & 1) == 0 ? 1 : operandBytes;
        ArithmeticOperation operation = (ArithmeticOperation)(opcode >> 3);
        if ((opcode & 4) != 0)
        {
            uint immediate = FetchImmediate(ref next, bytes);
            ApplyArithmetic(operation, new Operand(0), bytes, immediate);
            return;
        }

        byte modRm = Fetch(ref next);
        Operand register = new((modRm >> 3) & 7);
        Operand rm = DecodeOperand(modRm, address32, segmentOverride, ref next);
        RequireLockableMemory(rm);
        if ((opcode & 2) == 0)
            ApplyArithmetic(operation, rm, bytes, ReadOperand(register, bytes));
        else
            ApplyArithmetic(operation, register, bytes, ReadOperand(rm, bytes));
    }

    private void ExecuteImmediateArithmetic(byte opcode, int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        int bytes = opcode == 0x80 ? 1 : operandBytes;
        byte modRm = Fetch(ref next);
        var operation = (ArithmeticOperation)((modRm >> 3) & 7);
        Operand destination = DecodeOperand(modRm, address32, segmentOverride, ref next);
        uint immediate = opcode == 0x83
            ? unchecked((uint)(sbyte)Fetch(ref next))
            : FetchImmediate(ref next, bytes);
        RequireLockableMemory(destination, modifiesDestination: operation != ArithmeticOperation.Compare);
        ApplyArithmetic(operation, destination, bytes, immediate);
    }

    private void ExecuteTest(byte opcode, int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        int bytes = (opcode & 1) == 0 ? 1 : operandBytes;
        if (opcode is 0xa8 or 0xa9)
        {
            uint immediate = FetchImmediate(ref next, bytes);
            ApplyArithmetic(ArithmeticOperation.Test, new Operand(0), bytes, immediate);
            return;
        }

        byte modRm = Fetch(ref next);
        Operand target = DecodeOperand(modRm, address32, segmentOverride, ref next);
        ApplyArithmetic(ArithmeticOperation.Test, target, bytes, ReadRegister((modRm >> 3) & 7, bytes));
    }

    private void ExecuteUnaryArithmetic(byte opcode, int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        int operation = (modRm >> 3) & 7;
        int bytes = opcode == 0xf6 ? 1 : operandBytes;
        Operand operand = DecodeOperand(modRm, address32, segmentOverride, ref next);
        RequireLockableMemory(operand, modifiesDestination: operation is 2 or 3);
        switch (operation)
        {
            case 0: // TEST r/m, imm
                uint immediate = FetchImmediate(ref next, bytes);
                ApplyArithmetic(ArithmeticOperation.Test, operand, bytes, immediate);
                break;
            case 2: // NOT r/m
                WriteOperand(operand, bytes, ~ReadOperand(operand, bytes, writeIntent: true));
                break;
            case 3: // NEG r/m
                uint previous = ReadOperand(operand, bytes, writeIntent: true);
                (uint result, uint flags) = CalculateArithmetic(ArithmeticOperation.Subtract, bytes, 0, previous);
                WriteOperand(operand, bytes, result);
                EFlags = (EFlags & ~ArithmeticFlags) | flags;
                break;
            case 4 or 5: // MUL, IMUL
                MultiplyAccumulator(ReadOperand(operand, bytes), bytes, signed: operation == 5);
                break;
            case 6 or 7: // DIV, IDIV
                DivideAccumulator(ReadOperand(operand, bytes), bytes, signed: operation == 7);
                break;
            default:
                throw new NotSupportedException($"Opcode {opcode:X2} /{operation} is not implemented.");
        }
    }

    private void ApplyArithmetic(ArithmeticOperation operation, Operand destination, int bytes, uint source)
    {
        bool writesResult = operation is not (ArithmeticOperation.Compare or ArithmeticOperation.Test);
        uint left = ReadOperand(destination, bytes, writeIntent: writesResult);
        (uint result, uint flags) = CalculateArithmetic(operation, bytes, left, source);
        if (writesResult)
            WriteOperand(destination, bytes, result);
        EFlags = (EFlags & ~ArithmeticFlags) | flags;
    }

    private void IncrementOrDecrement(Operand operand, int bytes, bool decrement)
    {
        ArithmeticOperation operation = decrement ? ArithmeticOperation.Subtract : ArithmeticOperation.Add;
        uint previous = ReadOperand(operand, bytes, writeIntent: true);
        (uint result, uint flags) = CalculateArithmetic(operation, bytes, previous, 1);
        WriteOperand(operand, bytes, result);
        EFlags = (EFlags & ~(ArithmeticFlags & ~Carry)) | (flags & ~Carry);
    }

    private (uint Result, uint Flags) CalculateArithmetic(ArithmeticOperation operation, int bytes, uint left, uint right)
    {
        uint mask = uint.MaxValue >> (32 - bytes * 8);
        uint signBit = 1u << (bytes * 8 - 1);
        right &= mask;
        uint incomingCarry = EFlags & Carry;
        uint result;
        uint flags = 0;
        switch (operation)
        {
            case ArithmeticOperation.Add:
            case ArithmeticOperation.AddWithCarry:
                ulong sum = (ulong)left + right;
                if (operation == ArithmeticOperation.AddWithCarry)
                    sum += incomingCarry;
                result = (uint)sum & mask;
                if (sum > mask)
                    flags |= Carry;
                if ((~(left ^ right) & (left ^ result) & signBit) != 0)
                    flags |= Overflow;
                if (((left ^ right ^ result) & 0x10) != 0)
                    flags |= AuxiliaryCarry;
                break;

            case ArithmeticOperation.Subtract:
            case ArithmeticOperation.SubtractWithBorrow:
            case ArithmeticOperation.Compare:
                ulong subtrahend = right;
                if (operation == ArithmeticOperation.SubtractWithBorrow)
                    subtrahend += incomingCarry;
                result = unchecked((uint)(left - subtrahend)) & mask;
                if (left < subtrahend)
                    flags |= Carry;
                if (((left ^ right) & (left ^ result) & signBit) != 0)
                    flags |= Overflow;
                if (((left ^ right ^ result) & 0x10) != 0)
                    flags |= AuxiliaryCarry;
                break;

            case ArithmeticOperation.And:
            case ArithmeticOperation.Test:
                result = left & right;
                break;
            case ArithmeticOperation.Or:
                result = left | right;
                break;
            case ArithmeticOperation.Xor:
                result = left ^ right;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(operation));
        }

        return (result, flags | ResultFlags(result, signBit));
    }

    private static uint ResultFlags(uint result, uint signBit)
    {
        uint flags = 0;
        if (result == 0)
            flags |= Zero;
        if ((result & signBit) != 0)
            flags |= Sign;
        if ((BitOperations.PopCount((byte)result) & 1) == 0)
            flags |= Parity;
        return flags;
    }
}
