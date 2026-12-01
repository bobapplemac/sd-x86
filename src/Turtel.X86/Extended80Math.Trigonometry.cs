using System.Globalization;
using System.Numerics;

namespace Turtel.X86;

internal enum X87TrigonometricOperation { Sine, Cosine, SineAndCosine, Tangent }

internal static partial class Extended80Math
{
    private const int FixedFractionBits = 256;
    private static readonly BigInteger FixedOne = BigInteger.One << FixedFractionBits;

    // Intel's internal reduction period is twice its 66-significant-bit approximation to pi.
    private static readonly BigInteger ReductionPi =
        BigInteger.Parse("0c90fdaa22168c234c", NumberStyles.HexNumber) << (FixedFractionBits - 66);
    private static readonly BigInteger MathematicalPi =
        BigInteger.Parse("3243f6a8885a308d313198a2e03707344a4093822299f31d0082efa98ec4e6c89",
            NumberStyles.HexNumber);

    public static bool TrigonometricArgumentOutOfRange(Extended80 value) =>
        !value.IsUnsupported && !value.IsNaN && !value.IsInfinity && value.Exponent >= Extended80.ExponentBias + 63;

    public static (X87Result Primary, X87Result Second) Trigonometric(
        Extended80 argument, X87TrigonometricOperation operation, ushort control)
    {
        if (argument.IsUnsupported || argument.IsInfinity)
            return (InvalidResult(), InvalidResult());
        if (argument.IsNaN)
        {
            var quiet = new X87Result(PropagateNaN(argument, argument),
                argument.IsSignallingNaN ? X87State.Invalid : (ushort)0);
            return (quiet, quiet);
        }

        control |= 0x0300; // Transcendental operations produce full extended precision.
        bool tangent = operation == X87TrigonometricOperation.Tangent;
        X87Result sine;
        X87Result cosine;
        if (argument.IsZero)
        {
            sine = new X87Result(argument);
            cosine = new X87Result(Extended80.One);
        }
        else if (TrueExponent(argument) < -96)
        {
            // Below this threshold the cubic correction is negligible compared to
            // the change from mapping the architectural period to mathematical pi.
            BigInteger magnitude = (BigInteger)argument.Significand * MathematicalPi;
            sine = RoundFinite(magnitude, ReductionPi, PowerOf(argument), argument.Negative, control);
            cosine = RoundFixed(FixedOne - 1, control);
        }
        else
        {
            (BigInteger sin, BigInteger cos) = SineAndCosineFixed(ToFixed(argument));
            if (tangent)
            {
                bool negative = sin.Sign != cos.Sign;
                return (RoundFinite(BigInteger.Abs(sin), BigInteger.Abs(cos), 0, negative, control),
                    new X87Result(Extended80.One));
            }

            sine = RoundFixed(sin, control);
            cosine = RoundFixed(cos, control);
        }

        return operation switch
        {
            X87TrigonometricOperation.Sine => (sine, default),
            X87TrigonometricOperation.Cosine => (cosine, default),
            X87TrigonometricOperation.SineAndCosine => (sine, cosine),
            _ => (sine, new X87Result(Extended80.One))
        };
    }

    private static BigInteger ToFixed(Extended80 value)
    {
        int shift = PowerOf(value) + FixedFractionBits;
        BigInteger magnitude = value.Significand;
        magnitude = shift >= 0 ? magnitude << shift : magnitude >> -shift;
        return value.Negative ? -magnitude : magnitude;
    }

    private static X87Result RoundFixed(BigInteger value, ushort control) =>
        value.IsZero ? new X87Result(default) :
        RoundFinite(BigInteger.Abs(value), BigInteger.One, -FixedFractionBits, value.Sign < 0, control);

    private static BigInteger MultiplyFixed(BigInteger left, BigInteger right) => (left * right) / FixedOne;

    private static (BigInteger Sine, BigInteger Cosine) SineAndCosineFixed(BigInteger argument)
    {
        BigInteger halfPeriod = ReductionPi >> 1;
        BigInteger quadrant = BigInteger.DivRem(argument, halfPeriod, out BigInteger residual);
        if (BigInteger.Abs(residual) * 2 > halfPeriod)
        {
            quadrant += residual.Sign;
            residual -= halfPeriod * residual.Sign;
        }

        // Evaluate the mathematical functions at a residual of at most pi/4,
        // after accounting for the architectural reduction period.
        BigInteger reduced = residual * MathematicalPi / ReductionPi;
        BigInteger negativeSquare = -MultiplyFixed(reduced, reduced);
        BigInteger sinTerm = reduced;
        BigInteger cosTerm = FixedOne;
        BigInteger sin = sinTerm;
        BigInteger cos = cosTerm;
        for (int n = 2; !sinTerm.IsZero || !cosTerm.IsZero; n += 2)
        {
            sinTerm = MultiplyFixed(sinTerm, negativeSquare) / (n * (n + 1));
            cosTerm = MultiplyFixed(cosTerm, negativeSquare) / (n * (n - 1));
            sin += sinTerm;
            cos += cosTerm;
        }

        return ((int)(quadrant & 3)) switch
        {
            0 => (sin, cos),
            1 => (cos, -sin),
            2 => (-sin, -cos),
            _ => (-cos, sin)
        };
    }
}
