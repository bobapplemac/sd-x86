using System.Numerics;

namespace Turtel.x86;

internal enum X87Operation
{
    Add,
    Multiply,
    Subtract,
    ReverseSubtract,
    Divide,
    ReverseDivide
}

internal readonly record struct X87Result(Extended80 Value, ushort Exceptions = 0, bool RoundedUp = false);

internal static partial class Extended80Math
{
    internal const ushort ZeroDivide = 0x04;
    internal const ushort Overflow = 0x08;
    internal const ushort Underflow = 0x10;
    internal const ushort Precision = 0x20;

    private const int MinimumExponent = -16_382;
    private const int MaximumExponent = 16_383;
    private const int ExponentWrap = 24_576;

    public static X87Result Calculate(X87Operation operation, Extended80 left, Extended80 right, ushort control)
    {
        if (left.IsUnsupported || right.IsUnsupported)
            return InvalidResult();

        if (left.IsSignallingNaN || right.IsSignallingNaN)
            return new X87Result(PropagateNaN(left, right), X87State.Invalid);
        if (left.IsNaN || right.IsNaN)
            return new X87Result(PropagateNaN(left, right));

        if (operation is X87Operation.ReverseSubtract or X87Operation.ReverseDivide)
            (left, right) = (right, left);
        if (operation is X87Operation.Subtract or X87Operation.ReverseSubtract)
            right = right with { SignExponent = (ushort)(right.SignExponent ^ 0x8000) };

        return operation switch
        {
            X87Operation.Add or X87Operation.Subtract or X87Operation.ReverseSubtract => Add(left, right, control),
            X87Operation.Multiply => Multiply(left, right, control),
            X87Operation.Divide or X87Operation.ReverseDivide => Divide(left, right, control),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
    }

    public static int Compare(Extended80 left, Extended80 right)
    {
        if (left.IsZero && right.IsZero)
            return 0;
        if (left.Negative != right.Negative)
            return left.Negative ? -1 : 1;

        int comparison = Math.Max(1, left.Exponent).CompareTo(Math.Max(1, right.Exponent));
        if (comparison == 0)
            comparison = left.Significand.CompareTo(right.Significand);
        return left.Negative ? -comparison : comparison;
    }

    private static X87Result Add(Extended80 left, Extended80 right, ushort control)
    {
        if (left.IsInfinity || right.IsInfinity)
            return left.IsInfinity && right.IsInfinity && left.Negative != right.Negative
                ? InvalidResult()
                : new X87Result(left.IsInfinity ? left : right);

        int leftPower = PowerOf(left);
        int rightPower = PowerOf(right);
        int power = Math.Min(leftPower, rightPower);
        BigInteger a = (BigInteger)left.Significand << (leftPower - power);
        BigInteger b = (BigInteger)right.Significand << (rightPower - power);
        if (left.Negative)
            a = -a;
        if (right.Negative)
            b = -b;
        BigInteger sum = a + b;

        if (sum.IsZero)
        {
            bool negative = left.IsZero && right.IsZero && left.Negative == right.Negative
                ? left.Negative : RoundingControl(control) == 1;
            return new X87Result(Zero(negative));
        }

        return RoundFinite(BigInteger.Abs(sum), BigInteger.One, power, sum.Sign < 0, control);
    }

    private static X87Result Multiply(Extended80 left, Extended80 right, ushort control)
    {
        bool negative = left.Negative != right.Negative;
        if (left.IsInfinity || right.IsInfinity)
            return left.IsZero || right.IsZero ? InvalidResult() : new X87Result(Infinity(negative));
        if (left.IsZero || right.IsZero)
            return new X87Result(Zero(negative));

        BigInteger product = (BigInteger)left.Significand * right.Significand;
        return RoundFinite(product, BigInteger.One, PowerOf(left) + PowerOf(right), negative, control);
    }

    private static X87Result Divide(Extended80 left, Extended80 right, ushort control)
    {
        bool negative = left.Negative != right.Negative;
        if ((left.IsInfinity && right.IsInfinity) || (left.IsZero && right.IsZero))
            return InvalidResult();
        if (left.IsInfinity)
            return new X87Result(Infinity(negative));
        if (right.IsZero)
            return new X87Result(Infinity(negative), ZeroDivide);
        if (left.IsZero || right.IsInfinity)
            return new X87Result(Zero(negative));

        return RoundFinite(left.Significand, right.Significand, PowerOf(left) - PowerOf(right), negative, control);
    }

    // The exact finite magnitude is (numerator / denominator) × 2^power.
    // Choose the precision's binary grid before quantizing, so rounding never depends on host floating point.
    private static X87Result RoundFinite(BigInteger numerator, BigInteger denominator, int power,
        bool negative, ushort control)
    {
        int precision = PrecisionBits(control);
        int rounding = RoundingControl(control);
        int exponent = RatioExponent(numerator, denominator) + power;
        BigInteger rounded = Quantize(numerator, denominator, power - exponent + precision - 1,
            negative, rounding, out bool inexact, out bool roundedUp);
        // Rounding a normalized significand can carry into one additional bit.
        if (rounded.GetBitLength() > precision)
        {
            rounded >>= 1;
            exponent++;
        }

        ushort exceptions = inexact ? Precision : (ushort)0;
        if (exponent > MaximumExponent)
        {
            if ((control & Overflow) == 0)
            {
                int adjustedExponent = exponent - ExponentWrap;
                Extended80 adjusted = adjustedExponent > MaximumExponent
                    ? Infinity(negative) : Pack(rounded, precision, adjustedExponent, negative);
                return new X87Result(adjusted, (ushort)(Overflow | exceptions), roundedUp);
            }

            bool useInfinity = rounding == 0 || (rounding == 1 && negative) || (rounding == 2 && !negative);
            Extended80 result = useInfinity ? Infinity(negative) :
                Pack((BigInteger.One << precision) - 1, precision, MaximumExponent, negative);
            return new X87Result(result, Overflow | Precision, useInfinity);
        }

        if (exponent >= MinimumExponent)
            return new X87Result(Pack(rounded, precision, exponent, negative), exceptions, roundedUp);

        if ((control & Underflow) == 0)
        {
            int adjustedExponent = exponent + ExponentWrap;
            Extended80 adjusted = adjustedExponent < MinimumExponent
                ? Zero(negative) : Pack(rounded, precision, adjustedExponent, negative);
            return new X87Result(adjusted, (ushort)(Underflow | exceptions), roundedUp);
        }

        // Quantize the exact ratio again on the subnormal grid to avoid double rounding.
        rounded = Quantize(numerator, denominator, power - MinimumExponent + precision - 1,
            negative, rounding, out inexact, out roundedUp);
        if (rounded.GetBitLength() >= precision)
            return new X87Result(Pack(rounded, precision, MinimumExponent, negative),
                inexact ? Precision : (ushort)0, roundedUp);

        ulong significand = (ulong)rounded << (64 - precision);
        return new X87Result(new Extended80(significand, Sign(negative)),
            inexact ? (ushort)(Underflow | Precision) : (ushort)0, roundedUp);
    }

    private static int RatioExponent(BigInteger numerator, BigInteger denominator)
    {
        int estimate = checked((int)(numerator.GetBitLength() - denominator.GetBitLength()));
        bool below = estimate >= 0 ? numerator < (denominator << estimate) : (numerator << -estimate) < denominator;
        return below ? estimate - 1 : estimate;
    }

    private static BigInteger Quantize(BigInteger numerator, BigInteger denominator, int shift,
        bool negative, int rounding, out bool inexact, out bool roundedUp)
    {
        if (shift >= 0)
            numerator <<= shift;
        else
            denominator <<= -shift;

        BigInteger result = BigInteger.DivRem(numerator, denominator, out BigInteger remainder);
        inexact = !remainder.IsZero;
        roundedUp = inexact && rounding switch
        {
            0 => (remainder << 1) > denominator || ((remainder << 1) == denominator && !result.IsEven),
            1 => negative,
            2 => !negative,
            _ => false
        };
        return roundedUp ? result + 1 : result;
    }

    private static Extended80 Pack(BigInteger significand, int precision, int exponent, bool negative) =>
        new((ulong)significand << (64 - precision), (ushort)(Sign(negative) | (exponent + Extended80.ExponentBias)));

    private static int PowerOf(Extended80 value) => Math.Max(1, value.Exponent) - Extended80.ExponentBias - 63;

    private static int PrecisionBits(ushort control) => ((control >> 8) & 3) switch { 0 => 24, 2 => 53, _ => 64 };
    private static int RoundingControl(ushort control) => (control >> 10) & 3;

    private static Extended80 PropagateNaN(Extended80 left, Extended80 right)
    {
        Extended80 selected = !left.IsNaN ? right : !right.IsNaN ? left :
            left.Significand >= right.Significand ? left : right;
        return selected with { Significand = selected.Significand | Extended80.QuietBit };
    }

    private static X87Result InvalidResult() => new(Extended80.Indefinite, X87State.Invalid);

    private static ushort Sign(bool negative) => negative ? (ushort)0x8000 : (ushort)0;

    private static Extended80 Zero(bool negative) => new(0, Sign(negative));

    private static Extended80 Infinity(bool negative) =>
        new(Extended80.IntegerBit, (ushort)(Sign(negative) | Extended80.SpecialExponent));
}
