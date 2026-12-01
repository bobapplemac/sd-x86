namespace Turtel.X86;

public sealed partial class Processor
{
    private void ExecuteX87Trigonometric(byte opcode)
    {
        X87TrigonometricOperation operation = opcode switch
        {
            0xf2 => X87TrigonometricOperation.Tangent,
            0xfb => X87TrigonometricOperation.SineAndCosine,
            0xfe => X87TrigonometricOperation.Sine,
            _ => X87TrigonometricOperation.Cosine
        };
        if (!x87.ReadRegister(0, out Extended80 argument))
            return;
        if (Extended80Math.TrigonometricArgumentOutOfRange(argument))
        {
            x87.SetCondition2(true);
            return;
        }

        bool push = operation is X87TrigonometricOperation.SineAndCosine or X87TrigonometricOperation.Tangent;
        if (push && !CheckX87PairSpace())
            return;
        if (argument.IsDenormal && !x87.Signal(X87State.Denormal))
            return;

        (X87Result primary, X87Result second) = Extended80Math.Trigonometric(argument, operation, x87.Control);
        ushort exceptions = (ushort)(primary.Exceptions | second.Exceptions);
        if (!x87.Signal(exceptions) && (exceptions & X87State.Invalid) != 0)
            return;

        x87.SetCondition2(false);
        if (push)
        {
            x87.Push(second.Value);
            x87.WriteRegister(1, primary.Value);
        }
        else
        {
            x87.WriteRegister(0, primary.Value);
        }
        x87.SetCondition1(primary.RoundedUp || second.RoundedUp);
    }

    private void ExecuteX87Logarithmic(byte opcode)
    {
        if (!x87.ReadRegister(0, out Extended80 argument))
            return;

        if (opcode == 0xf0) // F2XM1
        {
            if (argument.IsDenormal && !x87.Signal(X87State.Denormal))
                return;
            X87Result result = Extended80Math.TwoToPowerMinusOne(argument, x87.Control);
            if (x87.Signal(result.Exceptions) || (result.Exceptions & X87State.Invalid) == 0)
            {
                x87.SetCondition1(result.RoundedUp);
                x87.WriteRegister(0, result.Value);
            }
            return;
        }

        if (!x87.ReadRegister(1, out Extended80 second))
            return;
        X87Result binary = opcode == 0xf3
            ? Extended80Math.Arctangent(argument, second, x87.Control)
            : Extended80Math.LogarithmProduct(argument, second, addOne: opcode == 0xf9, x87.Control);
        const ushort BeforeRounding = X87State.Invalid | Extended80Math.ZeroDivide;
        bool noArithmeticFault = (binary.Exceptions & BeforeRounding) == 0;
        if (noArithmeticFault && !argument.IsNaN && !second.IsNaN &&
            (argument.IsDenormal || second.IsDenormal) && !x87.Signal(X87State.Denormal))
            return;
        if (!x87.Signal(binary.Exceptions) && !noArithmeticFault)
            return;

        x87.SetCondition1(binary.RoundedUp);
        x87.WriteRegister(1, binary.Value);
        x87.Pop();
    }
}
