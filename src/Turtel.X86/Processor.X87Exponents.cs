namespace Turtel.X86;

public sealed partial class Processor
{
    private void ExtractX87Exponent()
    {
        if (!CheckX87PairSpace())
            return;
        if (!x87.ReadRegister(0, out Extended80 value) ||
            (value.IsDenormal && !x87.Signal(X87State.Denormal)))
            return;

        (Extended80 significand, Extended80 exponent, ushort exceptions) = Extended80Math.Extract(value);
        if (!x87.Signal(exceptions))
            return;
        x87.Push(significand);
        x87.WriteRegister(1, exponent);
    }

    private bool CheckX87PairSpace()
    {
        if (x87.IsEmpty(7))
            return true;

        x87.Push(Extended80.Indefinite);
        if ((x87.Control & X87State.Invalid) != 0)
            x87.WriteRegister(1, Extended80.Indefinite);
        return false;
    }

    private void ScaleX87Value()
    {
        if (!ReadX87Pair(out Extended80 value, out Extended80 adjustment))
            return;

        X87Result result = Extended80Math.Scale(value, adjustment, x87.Control);
        if (!x87.Signal(result.Exceptions) && (result.Exceptions & X87State.Invalid) != 0)
            return;
        x87.SetCondition1(result.RoundedUp);
        x87.WriteRegister(0, result.Value);
    }

    private void ReduceX87Remainder(bool nearest)
    {
        if (!ReadX87Pair(out Extended80 dividend, out Extended80 divisor))
            return;

        X87Result result = Extended80Math.Remainder(dividend, divisor, nearest, x87.Control,
            out bool incomplete, out int quotient);
        if (!x87.Signal(result.Exceptions) && (result.Exceptions & X87State.Invalid) != 0)
            return;

        x87.WriteRegister(0, result.Value);
        if (incomplete)
        {
            x87.SetConditions(2, condition1: false); // C2 indicates further reduction.
        }
        else
        {
            int conditionCodes = ((quotient & 4) >> 2) | ((quotient & 2) << 1);
            x87.SetConditions(conditionCodes, condition1: (quotient & 1) != 0);
        }
    }

    private bool ReadX87Pair(out Extended80 top, out Extended80 next)
    {
        next = default;
        if (!x87.ReadRegister(0, out top) || !x87.ReadRegister(1, out next))
            return false;

        bool special = top.IsUnsupported || next.IsUnsupported || top.IsNaN || next.IsNaN;
        return special || (!top.IsDenormal && !next.IsDenormal) || x87.Signal(X87State.Denormal);
    }
}
