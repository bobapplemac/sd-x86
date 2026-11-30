using System.Numerics;

namespace Turtel.X86;

/// <summary>The x87 double-extended encoding, including its explicit integer bit.</summary>
public readonly record struct Extended80(ulong Significand, ushort SignExponent)
{
    internal const ulong IntegerBit = 1UL << 63;
    internal const ulong QuietBit = 1UL << 62;
    internal const int ExponentBias = 16_383;
    internal const int SpecialExponent = 0x7fff;

    internal static Extended80 One => new(IntegerBit, ExponentBias);
    internal static Extended80 Indefinite => new(IntegerBit | QuietBit, 0xffff);

    internal int Exponent => SignExponent & 0x7fff;
    internal bool Negative => (SignExponent & 0x8000) != 0;
    internal bool IsZero => Exponent == 0 && Significand == 0;
    internal bool IsInfinity => Exponent == SpecialExponent && Significand == IntegerBit;
    internal bool IsNaN => Exponent == SpecialExponent && Significand > IntegerBit;
    internal bool IsSignallingNaN => IsNaN && (Significand & QuietBit) == 0;
    internal bool IsDenormal => Exponent == 0 && Significand is > 0 and < IntegerBit;
    internal bool IsUnsupported => Exponent != 0 && (Significand & IntegerBit) == 0;

    internal ushort Tag
    {
        get
        {
            if (IsZero)
                return 1;
            if (Exponent is 0 or SpecialExponent || (Significand & IntegerBit) == 0)
                return 2;
            return 0;
        }
    }

    internal static Extended80 FromIeee(ulong encoding, int fractionBits, int exponentBits,
        out bool denormal, out bool signallingNaN)
    {
        int exponentLimit = (1 << exponentBits) - 1;
        int exponent = (int)((encoding >> fractionBits) & (uint)exponentLimit);
        ulong fraction = encoding & ((1UL << fractionBits) - 1);
        ushort sign = (ushort)(((encoding >> (fractionBits + exponentBits)) & 1) << 15);
        denormal = exponent == 0 && fraction != 0;
        signallingNaN = false;

        if (exponent == 0 && fraction == 0)
            return new Extended80(0, sign);

        if (exponent == exponentLimit)
        {
            ulong significand = IntegerBit | (fraction << (63 - fractionBits));
            if (fraction != 0 && (significand & QuietBit) == 0)
            {
                signallingNaN = true;
                significand |= QuietBit;
            }
            return new Extended80(significand, (ushort)(sign | SpecialExponent));
        }

        int bias = exponentLimit >> 1;
        ulong mantissa = fraction;
        if (exponent != 0)
            mantissa |= 1UL << fractionBits;
        int highestBit = BitOperations.Log2(mantissa);
        int power = Math.Max(exponent, 1) - bias - fractionBits + highestBit;
        return new Extended80(mantissa << (63 - highestBit), (ushort)(sign | (power + ExponentBias)));
    }
}
