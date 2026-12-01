using System.Numerics;

namespace Turtel.X86;

internal static partial class Extended80Math
{
    public static X87Result Arctangent(Extended80 x, Extended80 y, ushort control)
    {
        if (x.IsUnsupported || y.IsUnsupported)
            return InvalidResult();
        if (x.IsNaN || y.IsNaN)
            return new X87Result(PropagateNaN(x, y), x.IsSignallingNaN || y.IsSignallingNaN ? X87State.Invalid : (ushort)0);

        control |= 0x0300;
        BigInteger angle;
        if (y.IsZero || (x.IsInfinity && !y.IsInfinity))
        {
            if (!x.Negative)
                return new X87Result(Zero(y.Negative));
            angle = MathematicalPi;
        }
        else if (x.IsZero || (y.IsInfinity && !x.IsInfinity))
        {
            angle = MathematicalPi >> 1;
        }
        else if (x.IsInfinity && y.IsInfinity)
        {
            angle = x.Negative ? (MathematicalPi * 3) >> 2 : MathematicalPi >> 2;
        }
        else
        {
            int powerDifference = PowerOf(y) - PowerOf(x);
            BigInteger numerator = (BigInteger)y.Significand << Math.Max(powerDifference, 0);
            BigInteger denominator = (BigInteger)x.Significand << Math.Max(-powerDifference, 0);
            if (!x.Negative && RatioExponent(numerator, denominator) < -96)
            {
                // Preserve the relative precision of a tiny angle and its correction toward zero.
                BigInteger adjusted = (numerator << 128) - 1;
                return RoundFinite(adjusted, denominator, -128, y.Negative, control);
            }

            bool reciprocal = numerator > denominator;
            if (reciprocal)
                (numerator, denominator) = (denominator, numerator);
            BigInteger ratio = (numerator << FixedFractionBits) / denominator;
            angle = ArctangentFixed(ratio);
            if (reciprocal)
                angle = (MathematicalPi >> 1) - angle;
            if (x.Negative)
                angle = MathematicalPi - angle;
        }

        return RoundFixed(y.Negative ? -angle : angle, control);
    }

    private static BigInteger ArctangentFixed(BigInteger ratio)
    {
        BigInteger offset = 0;
        if (ratio > (FixedOne >> 1))
        {
            // atan(r) = pi/4 + atan((r-1)/(r+1)). The transformed magnitude is at most 1/3.
            ratio = ((ratio - FixedOne) << FixedFractionBits) / (ratio + FixedOne);
            offset = MathematicalPi >> 2;
        }

        BigInteger negativeSquare = -MultiplyFixed(ratio, ratio);
        BigInteger term = ratio;
        BigInteger sum = term;
        for (int n = 3; !term.IsZero; n += 2)
        {
            term = MultiplyFixed(term, negativeSquare);
            sum += term / n;
        }

        return offset + sum;
    }
}
