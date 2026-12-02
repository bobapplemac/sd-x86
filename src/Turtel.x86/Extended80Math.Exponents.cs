using System.Numerics;

namespace Turtel.x86;

internal static partial class Extended80Math
{
    public static X87Result Scale(Extended80 value, Extended80 adjustment, ushort control)
    {
        if (value.IsUnsupported || adjustment.IsUnsupported)
            return InvalidResult();
        if (value.IsNaN || adjustment.IsNaN)
            return new X87Result(PropagateNaN(value, adjustment),
                value.IsSignallingNaN || adjustment.IsSignallingNaN ? X87State.Invalid : (ushort)0);

        if (adjustment.IsInfinity)
        {
            if (adjustment.Negative ? value.IsInfinity : value.IsZero)
                return InvalidResult();
            return new X87Result(adjustment.Negative ? Zero(value.Negative) : Infinity(value.Negative));
        }
        if (value.IsZero || value.IsInfinity)
            return new X87Result(value);

        int limit = 65_536;
        BigInteger count = Quantize(adjustment.Significand, BigInteger.One, PowerOf(adjustment),
            adjustment.Negative, rounding: 3, out _, out _);
        int shift = (int)BigInteger.Min(count, limit);
        if (adjustment.Negative)
            shift = -shift;

        // Any shift beyond this bound has the same overflow or underflow classification.
        return RoundFinite(value.Significand, BigInteger.One, PowerOf(value) + shift, value.Negative,
            (ushort)(control | 0x0300)); // FSCALE uses the full significand.
    }

    public static X87Result Remainder(Extended80 dividend, Extended80 divisor, bool nearest,
        ushort control, out bool incomplete, out int quotientBits)
    {
        incomplete = false;
        quotientBits = 0;
        if (dividend.IsUnsupported || divisor.IsUnsupported)
            return InvalidResult();
        if (dividend.IsNaN || divisor.IsNaN)
            return new X87Result(PropagateNaN(dividend, divisor),
                dividend.IsSignallingNaN || divisor.IsSignallingNaN ? X87State.Invalid : (ushort)0);
        if (divisor.IsZero || dividend.IsInfinity)
            return InvalidResult();
        if (dividend.IsZero || divisor.IsInfinity)
            return new X87Result(dividend);

        int dividendPower = PowerOf(dividend);
        int divisorPower = PowerOf(divisor);
        int exponentDifference = TrueExponent(dividend) - TrueExponent(divisor);
        incomplete = exponentDifference >= 64;
        if (incomplete)
        {
            // Intel permits reduction by 32 to 63 exponent bits per partial step.
            divisorPower += exponentDifference - 32;
        }

        int commonPower = Math.Min(dividendPower, divisorPower);
        BigInteger scaledDividend = (BigInteger)dividend.Significand << (dividendPower - commonPower);
        BigInteger scaledDivisor = (BigInteger)divisor.Significand << (divisorPower - commonPower);
        BigInteger quotient = BigInteger.DivRem(scaledDividend, scaledDivisor, out BigInteger remainder);
        if (nearest && !incomplete)
        {
            int midpoint = (remainder << 1).CompareTo(scaledDivisor);
            if (midpoint > 0 || (midpoint == 0 && !quotient.IsEven))
            {
                quotient++;
                remainder -= scaledDivisor;
            }
        }

        quotientBits = (int)(quotient & 7);
        if (remainder.IsZero)
            return new X87Result(Zero(dividend.Negative));
        return RoundFinite(BigInteger.Abs(remainder), BigInteger.One, commonPower,
            dividend.Negative ^ (remainder.Sign < 0), (ushort)(control | 0x0300));
    }

    public static (Extended80 Significand, Extended80 Exponent, ushort Exceptions) Extract(Extended80 value)
    {
        if (value.IsUnsupported)
            return (Extended80.Indefinite, Extended80.Indefinite, X87State.Invalid);
        if (value.IsNaN)
        {
            Extended80 quiet = PropagateNaN(value, value);
            return (quiet, quiet, value.IsSignallingNaN ? X87State.Invalid : (ushort)0);
        }
        if (value.IsZero)
            return (value, Infinity(negative: true), ZeroDivide);
        if (value.IsInfinity)
            return (value, Infinity(negative: false), 0);

        int highestBit = BitOperations.Log2(value.Significand);
        var normalized = new Extended80(value.Significand << (63 - highestBit),
            (ushort)(Sign(value.Negative) | Extended80.ExponentBias));
        return (normalized, FromInteger(highestBit + PowerOf(value)), 0);
    }

    private static int TrueExponent(Extended80 value) => BitOperations.Log2(value.Significand) + PowerOf(value);
}
