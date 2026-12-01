using System.Numerics;

namespace Turtel.X86;

internal static partial class Extended80Math
{
    public static X87Result SquareRoot(Extended80 value, ushort control)
    {
        if (value.IsUnsupported)
            return InvalidResult();
        if (value.IsNaN)
            return new X87Result(PropagateNaN(value, value), value.IsSignallingNaN ? X87State.Invalid : (ushort)0);
        if (value.IsZero)
            return new X87Result(value); // Square root preserves the sign of zero.
        if (value.Negative)
            return InvalidResult();
        if (value.IsInfinity)
            return new X87Result(value);

        int precision = PrecisionBits(control);
        int power = PowerOf(value);
        int exponent = (BitOperations.Log2(value.Significand) + power) >> 1;
        int shift = power + 2 * (precision - 1 - exponent);
        BigInteger numerator = (BigInteger)value.Significand << Math.Max(0, shift);
        BigInteger denominator = BigInteger.One << Math.Max(0, -shift);

        // The candidate is the largest integer with candidate² <= numerator / denominator.
        BigInteger candidate = IntegerSquareRoot(numerator / denominator);
        bool inexact = candidate * candidate * denominator != numerator;
        bool roundedUp = false;
        if (inexact)
        {
            BigInteger midpoint = candidate * 2 + 1;
            int midpointComparison = (numerator * 4).CompareTo(midpoint * midpoint * denominator);
            roundedUp = RoundingControl(control) switch
            {
                0 => midpointComparison > 0 || (midpointComparison == 0 && !candidate.IsEven),
                2 => true,
                _ => false
            };
            if (roundedUp)
                candidate++;
        }

        if (candidate == BigInteger.One << precision)
        {
            candidate >>= 1;
            exponent++;
        }

        return new X87Result(Pack(candidate, precision, exponent, negative: false),
            inexact ? Precision : (ushort)0, roundedUp);
    }

    private static BigInteger IntegerSquareRoot(BigInteger value)
    {
        BigInteger estimate = BigInteger.One << ((int)value.GetBitLength() + 1) / 2;
        for (;;)
        {
            BigInteger next = (estimate + value / estimate) >> 1;
            if (next >= estimate)
                return estimate;
            estimate = next;
        }
    }
}
