namespace Turtel.X86;

public sealed partial class Processor
{
    private void ExecuteShift(byte opcode, int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        int operation = (modRm >> 3) & 7;
        int bytes = (opcode & 1) == 0 ? 1 : operandBytes;
        Operand operand = DecodeOperand(modRm, address32, segmentOverride, ref next);
        int count = opcode switch
        {
            0xc0 or 0xc1 => Fetch(ref next) & 31,
            0xd0 or 0xd1 => 1,
            _ => (int)(registers[1] & 31)
        };
        if (operation <= 3)
        {
            Rotate(operand, bytes, operation, count);
            return;
        }
        if (operation is not (4 or 5 or 7))
            throw new NotSupportedException($"Shift opcode {opcode:X2} /{operation} is not implemented.");

        uint original = ReadOperand(operand, bytes, writeIntent: count != 0);
        if (count == 0)
            return;

        uint mask = uint.MaxValue >> (32 - bytes * 8);
        uint signBit = 1u << (bytes * 8 - 1);
        uint result = original;
        uint carry = 0;
        for (int i = 0; i < count; i++)
        {
            if (operation == 4) // SHL
            {
                carry = (result & signBit) != 0 ? Carry : 0;
                result = (result << 1) & mask;
            }
            else
            {
                carry = result & Carry;
                uint sign = operation == 7 ? result & signBit : 0;
                result = (result >> 1) | sign;
            }
        }

        uint flags = carry | ResultFlags(result, signBit);
        if (count == 1)
        {
            bool overflow = operation switch
            {
                4 => ((result & signBit) != 0) != (carry != 0),
                5 => (original & signBit) != 0,
                _ => false
            };
            if (overflow)
                flags |= Overflow;
        }

        WriteOperand(operand, bytes, result);
        EFlags = (EFlags & ~ArithmeticFlags) | flags;
    }

    private void Rotate(Operand operand, int bytes, int operation, int count)
    {
        int width = bytes * 8;
        bool throughCarry = operation >= 2;
        int steps = throughCarry ? count % (width + 1) : count;
        uint result = ReadOperand(operand, bytes, writeIntent: steps != 0);
        if (steps == 0)
            return;

        uint mask = uint.MaxValue >> (32 - width);
        uint signBit = 1u << (width - 1);
        bool left = (operation & 1) == 0;
        uint carry = EFlags & Carry;
        for (int i = 0; i < steps; i++)
        {
            uint shiftedOut = left ? (result >> (width - 1)) : (result & 1);
            uint shiftedIn = throughCarry ? carry : shiftedOut;
            result = left ? ((result << 1) | shiftedIn) & mask : (result >> 1) | (shiftedIn << (width - 1));
            carry = shiftedOut;
        }

        uint flags = (EFlags & ~Carry) | carry;
        if (count == 1)
        {
            bool sign = (result & signBit) != 0;
            bool other = left ? carry != 0 : (result & (signBit >> 1)) != 0;
            flags = (flags & ~Overflow) | (sign != other ? Overflow : 0);
        }
        WriteOperand(operand, bytes, result);
        EFlags = flags;
    }

    private void ExecuteDoubleShift(byte opcode, int bytes, bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        Operand destination = DecodeOperand(modRm, address32, segmentOverride, ref next);
        int count = (opcode & 1) == 0 ? Fetch(ref next) & 31 : (int)(registers[1] & 31);
        uint original = ReadOperand(destination, bytes, writeIntent: count != 0);
        if (count == 0)
            return;

        uint source = ReadRegister((modRm >> 3) & 7, bytes);
        int width = bytes * 8;
        uint mask = uint.MaxValue >> (32 - width);
        uint signBit = 1u << (width - 1);
        bool left = opcode is 0xa4 or 0xa5;
        ulong concatenated = left ? ((ulong)original << width) | source : ((ulong)source << width) | original;
        uint result = (uint)(left ? (concatenated << count) >> width : concatenated >> count) & mask;
        int carryIndex = left ? width * 2 - count : count - 1;
        uint carry = (uint)((concatenated >> carryIndex) & 1);
        uint flags = carry | ResultFlags(result, signBit);
        if (count == 1 && ((original ^ result) & signBit) != 0)
            flags |= Overflow;

        WriteOperand(destination, bytes, result);
        EFlags = (EFlags & ~ArithmeticFlags) | flags;
    }
}
