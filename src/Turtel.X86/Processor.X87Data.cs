namespace Turtel.X86;

public sealed partial class Processor
{
    private void LoadX87Constant(byte encoding)
    {
        if (encoding is 0xe8 or 0xee)
        {
            x87.Push(encoding == 0xe8 ? Extended80.One : default);
            return;
        }

        // The directed rounding values differ by one low significand bit.
        (ulong lower, int exponent) = encoding switch
        {
            0xe9 => (0xd49a784bcd1b8afeUL, 0x4000), // log2(10)
            0xea => (0xb8aa3b295c17f0bbUL, 0x3fff), // log2(e)
            0xeb => (0xc90fdaa22168c234UL, 0x4000), // pi
            0xec => (0x9a209a84fbcff798UL, 0x3ffd), // log10(2)
            0xed => (0xb17217f7d1cf79abUL, 0x3ffe), // ln(2)
            _ => throw new ArgumentOutOfRangeException(nameof(encoding))
        };
        int rounding = (x87.Control >> 10) & 3;
        ulong significand = rounding == 2 || (rounding == 0 && encoding != 0xe9) ? lower + 1 : lower;
        x87.Push(new Extended80(significand, (ushort)exponent));
    }

    private void ConditionalX87Move(byte opcode, int condition, int source)
    {
        uint flags = condition switch
        {
            0 => Carry,
            1 => Zero,
            2 => Carry | Zero,
            3 => Parity,
            _ => throw new ArgumentOutOfRangeException(nameof(condition))
        };
        bool matches = (EFlags & flags) != 0;
        if (matches == (opcode == 0xdb))
            return;

        bool emptyDestination = x87.IsEmpty(0);
        if (x87.ReadRegister(0, out _) && x87.ReadRegister(source, out Extended80 value))
            x87.WriteRegister(0, emptyDestination ? Extended80.Indefinite : value);
    }

    private void ExamineX87Value()
    {
        Extended80 value = x87.ReadRawRegister(0);
        int classification;
        if (x87.IsEmpty(0))
            classification = 5;
        else if (value.IsUnsupported)
            classification = 0;
        else if (value.IsNaN)
            classification = 1;
        else if (value.IsInfinity)
            classification = 3;
        else if (value.IsZero)
            classification = 4;
        else
            classification = value.Exponent == 0 ? 6 : 2;
        x87.SetConditions(classification, value.Negative);
    }

    private void LoadPackedDecimal(Operand operand)
    {
        uint address = ResolveOperandLinearAddress(operand, 10, write: false);
        CheckDataAlignment(address, 10, write: false);
        ulong low = ReadDataValue(address, 8);
        ushort high = (ushort)ReadData(unchecked(address + 8), 2);
        bool negative = (high & 0x8000) != 0;
        long magnitude = 0;
        // For valid inputs, the nine bytes hold eighteen decimal digits, least significant first.
        for (int i = 8; i >= 0; i--)
        {
            byte digits = i == 8 ? (byte)high : (byte)(low >> (i * 8));
            magnitude = magnitude * 100 + (digits >> 4) * 10 + (digits & 15);
        }

        if (negative && magnitude == 0)
            x87.Push(new Extended80(0, 0x8000));
        else
            x87.Push(Extended80Math.FromInteger(negative ? -magnitude : magnitude));
    }

    private void StorePackedDecimal(Operand operand)
    {
        const ulong DecimalLimit = 1_000_000_000_000_000_000;
        uint address = ResolveOperandLinearAddress(operand, 10, write: true);
        ValidateX87Store(address, 10);
        if (!x87.ReadRegister(0, out Extended80 value))
            return;

        (ulong encoding, ushort exceptions, bool roundedUp) = Extended80Math.ToInteger(value, 64, x87.Control);
        ulong magnitude = value.Negative ? unchecked(0UL - encoding) : encoding;
        ulong low = 0;
        ushort high;
        if (exceptions == X87State.Invalid || magnitude >= DecimalLimit)
        {
            if (!x87.Signal(X87State.Invalid))
                return;
            low = 0xc000_0000_0000_0000;
            high = ushort.MaxValue;
            roundedUp = false;
        }
        else
        {
            x87.Signal(exceptions);
            for (int i = 0; i < 16; i++)
            {
                low |= (magnitude % 10) << (i * 4);
                magnitude /= 10;
            }
            high = (ushort)((magnitude / 10 << 4) | (magnitude % 10) | (value.Negative ? 0x8000UL : 0));
        }
        x87.SetCondition1(roundedUp);
        WriteData(address, 8, low);
        WriteData(unchecked(address + 8), 2, high);
        x87.Pop();
    }
}
