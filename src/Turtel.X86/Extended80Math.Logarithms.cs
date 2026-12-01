using System.Globalization;
using System.Numerics;

namespace Turtel.X86;

internal static partial class Extended80Math
{
    private static readonly BigInteger FixedLogOfTwo =
        BigInteger.Parse("0b17217f7d1cf79abc9e3b39803f2f6af40f343267298b62d8a0d175b8baafa2b",
            NumberStyles.HexNumber);

    public static X87Result TwoToPowerMinusOne(Extended80 argument, ushort control)
    {
        if (argument.IsUnsupported)
            return InvalidResult();
        if (argument.IsNaN)
            return new X87Result(PropagateNaN(argument, argument),
                argument.IsSignallingNaN ? X87State.Invalid : (ushort)0);
        if (argument.IsZero)
            return new X87Result(argument);

        int exponent = TrueExponent(argument);
        if (exponent >= 0)
        {
            if (argument.Exponent == Extended80.ExponentBias && argument.Significand == Extended80.IntegerBit)
                return new X87Result(argument.Negative ? new Extended80(Extended80.IntegerBit, 0xbffe) : Extended80.One);
            return new X87Result(argument); // A finite argument outside [-1,1] has an undefined result.
        }

        control |= 0x0300;
        if (exponent < -96)
        {
            // Retain the input's scale when the higher terms cannot affect the output bound.
            BigInteger magnitude = argument.Significand * FixedLogOfTwo;
            return RoundFinite(magnitude, BigInteger.One, PowerOf(argument) - FixedFractionBits, argument.Negative, control);
        }

        BigInteger scaled = MultiplyFixed(ToFixed(argument), FixedLogOfTwo);
        BigInteger term = scaled;
        BigInteger sum = term;
        for (int n = 2; !term.IsZero; n++)
        {
            term = MultiplyFixed(term, scaled) / n;
            sum += term;
        }
        return RoundFixed(sum, control);
    }

    public static X87Result LogarithmProduct(Extended80 argument, Extended80 factor, bool addOne, ushort control)
    {
        if (argument.IsUnsupported || factor.IsUnsupported)
            return InvalidResult();
        if (argument.IsNaN || factor.IsNaN)
            return new X87Result(PropagateNaN(argument, factor),
                argument.IsSignallingNaN || factor.IsSignallingNaN ? X87State.Invalid : (ushort)0);

        bool isOne = argument.Exponent == Extended80.ExponentBias && argument.Significand == Extended80.IntegerBit;
        if (argument.Negative && !argument.IsZero && (!addOne || TrueExponent(argument) >= 0))
        {
            if (addOne && isOne && !factor.IsZero)
                return new X87Result(Infinity(!factor.Negative), factor.IsInfinity ? (ushort)0 : ZeroDivide);
            return InvalidResult();
        }

        if (argument.IsInfinity)
            return factor.IsZero ? InvalidResult() : new X87Result(Infinity(factor.Negative));
        if (!addOne && argument.IsZero)
        {
            if (factor.IsZero)
                return InvalidResult();
            return new X87Result(Infinity(!factor.Negative), factor.IsInfinity ? (ushort)0 : ZeroDivide);
        }

        bool zeroLogarithm = addOne ? argument.IsZero : isOne;
        bool negativeLogarithm = addOne ? argument.Negative : TrueExponent(argument) < 0;
        bool negative = factor.Negative ^ negativeLogarithm;
        if (factor.IsInfinity)
            return zeroLogarithm ? InvalidResult() : new X87Result(Infinity(negative));
        if (factor.IsZero || zeroLogarithm)
            return new X87Result(Zero(negative));

        control |= 0x0300;
        int power = PowerOf(argument);
        if (addOne && TrueExponent(argument) < -96)
        {
            // log2(1+x) is x/ln(2) to the required accuracy in this range.
            BigInteger scaledProduct = (BigInteger)argument.Significand * factor.Significand * FixedOne;
            return RoundFinite(scaledProduct, FixedLogOfTwo, power + PowerOf(factor), negative, control);
        }

        BigInteger magnitude = argument.Significand;
        if (addOne)
        {
            // Form 1+x as a dyadic integer so that inputs near zero retain all their bits.
            int commonPower = Math.Min(power, 0);
            magnitude <<= power - commonPower;
            if (argument.Negative)
                magnitude = -magnitude;
            magnitude += BigInteger.One << -commonPower;
            power = commonPower;
        }

        BigInteger logarithm = Log2Fixed(magnitude, power);
        BigInteger product = BigInteger.Abs(logarithm) * factor.Significand;
        return RoundFinite(product, BigInteger.One, PowerOf(factor) - FixedFractionBits, negative, control);
    }

    private static BigInteger Log2Fixed(BigInteger significand, int power)
    {
        int highestBit = (int)significand.GetBitLength() - 1;
        BigInteger leading = BigInteger.One << highestBit;
        // The atanh series for ln(m) converges with t=(m-1)/(m+1) in [0,1/3).
        BigInteger t = ((significand - leading) << FixedFractionBits) / (significand + leading);
        BigInteger square = MultiplyFixed(t, t);
        BigInteger term = t;
        BigInteger sum = term;
        for (int n = 3; !term.IsZero; n += 2)
        {
            term = MultiplyFixed(term, square);
            sum += term / n;
        }

        BigInteger logarithmOfMantissa = (sum << (FixedFractionBits + 1)) / FixedLogOfTwo;
        return ((BigInteger)(highestBit + power) << FixedFractionBits) + logarithmOfMantissa;
    }
}
