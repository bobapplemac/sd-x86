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
}
