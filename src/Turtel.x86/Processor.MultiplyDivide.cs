namespace Turtel.x86;

public sealed partial class Processor
{
    private static long SignExtend(uint value, int bytes) => bytes switch
    {
        1 => unchecked((sbyte)value),
        2 => unchecked((short)value),
        _ => unchecked((int)value)
    };

    private void ExecuteSignedMultiply(
        byte opcode, int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        int destination = (modRm >> 3) & 7;
        Operand source = DecodeOperand(modRm, address32, segmentOverride, ref next);
        uint other = opcode switch
        {
            0x69 => FetchImmediate(ref next, operandBytes),
            0x6b => unchecked((uint)(sbyte)Fetch(ref next)),
            _ => ReadRegister(destination, operandBytes)
        };

        long product = SignExtend(ReadOperand(source, operandBytes), operandBytes) * SignExtend(other, operandBytes);
        uint low = unchecked((uint)product);
        WriteRegister(destination, operandBytes, low);
        SetMultiplyFlags(product != SignExtend(low, operandBytes));
    }

    private void MultiplyAccumulator(uint source, int bytes, bool signed)
    {
        uint accumulator = ReadRegister(EaxRegister, bytes);
        int width = bytes * 8;
        ulong product;
        bool overflow;
        if (signed)
        {
            long signedProduct = SignExtend(accumulator, bytes) * SignExtend(source, bytes);
            product = unchecked((ulong)signedProduct);
            overflow = signedProduct != SignExtend(unchecked((uint)signedProduct), bytes);
        }
        else
        {
            product = (ulong)accumulator * source;
            overflow = (product >> width) != 0;
        }

        if (bytes == 1)
            WriteRegister(EaxRegister, 2, (uint)product);
        else
        {
            WriteRegister(EaxRegister, bytes, (uint)product);
            WriteRegister(EdxRegister, bytes, (uint)(product >> width));
        }
        SetMultiplyFlags(overflow);
    }

    private void SetMultiplyFlags(bool overflow)
    {
        const uint writtenFlags = Carry | Overflow;
        EFlags &= ~writtenFlags;
        if (overflow)
            EFlags |= writtenFlags;
    }

    private void DivideAccumulator(uint source, int bytes, bool signed)
    {
        int width = bytes * 8;
        ulong packed = bytes == 1
            ? ReadRegister(EaxRegister, 2)
            : ReadRegister(EaxRegister, bytes) | ((ulong)ReadRegister(EdxRegister, bytes) << width);
        if (source == 0)
            throw new CpuFault(0, null, "Divide by zero.");

        uint quotient;
        uint remainder;
        if (signed)
        {
            long dividend = bytes switch
            {
                1 => unchecked((short)packed),
                2 => unchecked((int)packed),
                _ => unchecked((long)packed)
            };
            long divisor = SignExtend(source, bytes);
            long limit = 1L << (width - 1);
            if (dividend == long.MinValue && divisor == -1)
                throw new CpuFault(0, null, "Divide overflow.");
            long signedQuotient = dividend / divisor;
            if (signedQuotient < -limit || signedQuotient >= limit)
                throw new CpuFault(0, null, "Divide overflow.");
            quotient = unchecked((uint)signedQuotient);
            remainder = unchecked((uint)(dividend % divisor));
        }
        else
        {
            ulong unsignedQuotient = packed / source;
            if (unsignedQuotient > (uint.MaxValue >> (32 - width)))
                throw new CpuFault(0, null, "Divide overflow.");
            quotient = (uint)unsignedQuotient;
            remainder = (uint)(packed % source);
        }

        WriteRegister(EaxRegister, bytes, quotient);
        WriteRegister(bytes == 1 ? 4 : 2, bytes, remainder);
    }
}
