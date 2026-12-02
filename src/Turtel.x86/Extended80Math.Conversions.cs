using System.Numerics;

namespace Turtel.x86;

internal static partial class Extended80Math
{
    public static Extended80 FromInteger(long value)
    {
        bool negative = value < 0;
        ulong magnitude = negative ? unchecked((ulong)-value) : (ulong)value;
        return FromIntegerMagnitude(magnitude, negative);
    }

    private static Extended80 FromIntegerMagnitude(ulong magnitude, bool negative)
    {
        if (magnitude == 0)
            return Zero(negative);

        int highestBit = BitOperations.Log2(magnitude);
        return new Extended80(magnitude << (63 - highestBit),
            (ushort)(Sign(negative) | (highestBit + Extended80.ExponentBias)));
    }

    public static (ulong Encoding, ushort Exceptions, bool RoundedUp) ToInteger(
        Extended80 value, int bits, ushort control)
    {
        BigInteger signedLimit = BigInteger.One << (bits - 1);
        ulong indefinite = (ulong)signedLimit;
        if (value.IsNaN || value.IsInfinity || value.IsUnsupported)
            return (indefinite, X87State.Invalid, false);

        BigInteger magnitude = Quantize(value.Significand, BigInteger.One, PowerOf(value),
            value.Negative, RoundingControl(control), out bool inexact, out bool roundedUp);
        BigInteger signed = value.Negative ? -magnitude : magnitude;
        if (signed < -signedLimit || signed >= signedLimit)
            return (indefinite, X87State.Invalid, false);

        return (unchecked((ulong)(long)signed), inexact ? Precision : (ushort)0, roundedUp);
    }

    public static X87Result RoundToInteger(Extended80 value, ushort control)
    {
        if (value.IsUnsupported)
            return InvalidResult();
        if (value.IsNaN)
            return new X87Result(PropagateNaN(value, value), value.IsSignallingNaN ? X87State.Invalid : (ushort)0);
        if (value.IsZero || value.IsInfinity || PowerOf(value) >= 0)
            return new X87Result(value);

        BigInteger magnitude = Quantize(value.Significand, BigInteger.One, PowerOf(value),
            value.Negative, RoundingControl(control), out bool inexact, out bool roundedUp);
        return new X87Result(FromIntegerMagnitude((ulong)magnitude, value.Negative),
            inexact ? Precision : (ushort)0, roundedUp);
    }

    public static (ulong Encoding, ushort Exceptions, bool RoundedUp) ToIeee(
        Extended80 value, int fractionBits, int exponentBits, ushort control)
    {
        int bias = (1 << (exponentBits - 1)) - 1;
        ulong sign = value.Negative ? 1UL << (fractionBits + exponentBits) : 0;
        ulong infinity = (ulong)((1 << exponentBits) - 1) << fractionBits;
        ulong quiet = 1UL << (fractionBits - 1);
        if (value.IsUnsupported)
            return ((1UL << (fractionBits + exponentBits)) | infinity | quiet, X87State.Invalid, false);
        if (value.IsNaN)
        {
            ulong fractionMask = (1UL << fractionBits) - 1;
            ulong payload = (value.Significand >> (63 - fractionBits)) & fractionMask;
            return (sign | infinity | quiet | payload, value.IsSignallingNaN ? X87State.Invalid : (ushort)0, false);
        }
        if (value.IsInfinity || value.IsZero)
            return (sign | (value.IsInfinity ? infinity : 0), 0, false);

        int power = PowerOf(value);
        int exponent = BitOperations.Log2(value.Significand) + power;
        int minimum = 1 - bias;
        int rounding = RoundingControl(control);
        int precisionExponent = Math.Max(exponent, minimum);
        ulong significand = (ulong)Quantize(value.Significand, BigInteger.One,
            power - precisionExponent + fractionBits, value.Negative, rounding, out bool inexact, out bool roundedUp);
        ulong hiddenBit = 1UL << fractionBits;

        if (exponent < minimum)
        {
            if ((control & Underflow) == 0)
                return (0, Underflow, false);

            // A value that rounds up to the smallest normal retains the same bit encoding.
            ushort status = !inexact ? (ushort)0 : significand < hiddenBit ? (ushort)(Underflow | Precision) : Precision;
            return (sign | significand, status, roundedUp);
        }

        if (significand == hiddenBit * 2)
        {
            significand >>= 1;
            exponent++;
        }
        if (exponent > bias)
        {
            if ((control & Overflow) == 0)
                return (0, Overflow, false);

            bool infinite = rounding == 0 || (rounding == 1 && value.Negative) || (rounding == 2 && !value.Negative);
            return (sign | (infinite ? infinity : infinity - 1), Overflow | Precision, infinite);
        }

        ulong exponentField = (ulong)(exponent + bias) << fractionBits;
        return (sign | exponentField | (significand - hiddenBit), inexact ? Precision : (ushort)0, roundedUp);
    }
}
