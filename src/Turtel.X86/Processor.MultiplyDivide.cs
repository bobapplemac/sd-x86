namespace Turtel.X86;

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
        uint accumulator = ReadRegister(0, bytes);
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
            WriteRegister(0, 2, (uint)product);
        else
        {
            WriteRegister(0, bytes, (uint)product);
            WriteRegister(2, bytes, (uint)(product >> width));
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
            ? ReadRegister(0, 2)
            : ReadRegister(0, bytes) | ((ulong)ReadRegister(2, bytes) << width);
        if (source == 0)
            throw new NotSupportedException("Delivery of a divide-by-zero fault is not implemented.");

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
                throw new NotSupportedException("Delivery of a divide-overflow fault is not implemented.");
            long signedQuotient = dividend / divisor;
            if (signedQuotient < -limit || signedQuotient >= limit)
                throw new NotSupportedException("Delivery of a divide-overflow fault is not implemented.");
            quotient = unchecked((uint)signedQuotient);
            remainder = unchecked((uint)(dividend % divisor));
        }
        else
        {
            ulong unsignedQuotient = packed / source;
            if (unsignedQuotient > (uint.MaxValue >> (32 - width)))
                throw new NotSupportedException("Delivery of a divide-overflow fault is not implemented.");
            quotient = (uint)unsignedQuotient;
            remainder = (uint)(packed % source);
        }

        WriteRegister(0, bytes, quotient);
        WriteRegister(bytes == 1 ? 4 : 2, bytes, remainder);
    }
}
