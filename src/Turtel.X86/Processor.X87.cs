namespace Turtel.X86;

public sealed partial class Processor
{
    private readonly X87State x87 = new();

    public ushort FpuControlWord => x87.Control;
    public ushort FpuStatusWord => x87.Status;
    public ushort FpuTagWord => x87.Tags;
    public ReadOnlySpan<Extended80> FpuRegisters => x87.Storage;

    private void WaitForFloatingPoint()
    {
        if ((Cr0 & 0x0a) == 0x0a)
            throw new NotSupportedException("Delivery of the FWAIT device-not-available fault is not implemented.");
        CheckPendingFloatingPointException();
    }

    private void CheckPendingFloatingPointException()
    {
        if (x87.ExceptionPending)
            throw new NotSupportedException("Delivery of the pending x87 exception is not implemented.");
    }

    private void ExecuteX87(byte opcode, int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        Operand operand = DecodeOperand(modRm, address32, segmentOverride, ref next);
        if ((Cr0 & 0x0c) != 0)
            throw new NotSupportedException("Delivery of an x87 device-not-available fault is not implemented.");

        int operation = (modRm >> 3) & 7;
        bool noWait = operand.IsRegister
            ? (opcode == 0xdb && modRm is 0xe2 or 0xe3) || (opcode == 0xdf && modRm == 0xe0)
            : operation is 6 or 7 && opcode is 0xd9 or 0xdd;
        if (!noWait)
            CheckPendingFloatingPointException();

        if (operand.IsRegister)
            ExecuteX87Register(opcode, modRm);
        else
            ExecuteX87Memory(opcode, operation, operand, format32: operandBytes == 4);

        bool control = operand.IsRegister
            ? noWait
            : (opcode == 0xd9 && operation >= 4) || (opcode == 0xdd && operation is 4 or 6 or 7);
        if (!control)
            RecordX87Pointers(opcode, modRm, operand);
    }

    private void ExecuteX87Register(byte opcode, byte modRm)
    {
        int index = modRm & 7;
        int operation = (modRm >> 3) & 7;
        if (opcode is 0xd8 or 0xdc or 0xde && operation is not (2 or 3))
        {
            int destination = opcode == 0xd8 ? 0 : index;
            int source = opcode == 0xd8 ? index : 0;
            if (x87.ReadRegister(source, out Extended80 value))
                ApplyX87Arithmetic(destination, value, DecodeX87Operation(operation, destinationIsTop: opcode == 0xd8),
                    pop: opcode == 0xde);
            return;
        }

        switch ((opcode, modRm))
        {
            case (0xd8, >= 0xd0 and <= 0xdf): // FCOM, FCOMP
                CompareX87Registers(index, unordered: false, integerFlags: false, pops: modRm < 0xd8 ? 0 : 1);
                break;
            case (0xdd, >= 0xe0 and <= 0xef): // FUCOM, FUCOMP
                CompareX87Registers(index, unordered: true, integerFlags: false, pops: modRm < 0xe8 ? 0 : 1);
                break;
            case (0xde, 0xd9) or (0xda, 0xe9): // FCOMPP, FUCOMPP
                CompareX87Registers(1, unordered: opcode == 0xda, integerFlags: false, pops: 2);
                break;
            case (0xdb or 0xdf, >= 0xe8 and <= 0xf7): // FCOMI/FUCOMI and the pop forms
                CompareX87Registers(index, unordered: modRm < 0xf0, integerFlags: true, pops: opcode == 0xdf ? 1 : 0);
                break;
            case (0xdb, 0xe2): // FNCLEX
                x87.ClearExceptions();
                break;
            case (0xdb, 0xe3): // FNINIT
                x87.Initialize();
                break;
            case (0xdf, 0xe0): // FNSTSW AX
                WriteRegister(0, 2, x87.Status);
                break;
            case (0xd9, 0xd0): // FNOP
                break;
            case (0xd9, 0xe8): // FLD1
                x87.Push(Extended80.One);
                break;
            case (0xd9, 0xee): // FLDZ
                x87.Push(default);
                break;
            case (0xd9, 0xf6 or 0xf7): // FDECSTP / FINCSTP
                x87.AdjustTop(modRm == 0xf6 ? -1 : 1);
                break;
            case (0xd9, >= 0xc0 and <= 0xc7): // FLD ST(i)
                if (x87.ReadRegister(index, out Extended80 loaded))
                    x87.Push(loaded);
                break;
            case (0xd9, >= 0xc8 and <= 0xcf): // FXCH ST(i)
                if (x87.ReadRegister(0, out Extended80 top) && x87.ReadRegister(index, out Extended80 other))
                {
                    x87.WriteRegister(0, other);
                    x87.WriteRegister(index, top);
                }
                x87.SetCondition1(false);
                break;
            case (0xdd, >= 0xc0 and <= 0xc7): // FFREE ST(i)
                x87.Free(index);
                break;
            case (0xdd, >= 0xd0 and <= 0xdf): // FST / FSTP ST(i)
                if (x87.ReadRegister(0, out Extended80 stored))
                {
                    x87.WriteRegister(index, stored);
                    if (modRm >= 0xd8)
                        x87.Pop();
                }
                x87.SetCondition1(false);
                break;
            case (0xd9, 0xe0 or 0xe1): // FCHS / FABS
                bool wasEmpty = x87.IsEmpty(0);
                if (x87.ReadRegister(0, out Extended80 source))
                {
                    ushort signExponent = source.SignExponent;
                    if (!wasEmpty)
                        signExponent = modRm == 0xe0 ? (ushort)(signExponent ^ 0x8000) : (ushort)(signExponent & 0x7fff);
                    x87.WriteRegister(0, source with { SignExponent = signExponent });
                }
                x87.SetCondition1(false);
                break;
            default:
                throw new NotSupportedException($"x87 register encoding {opcode:X2} {modRm:X2} is not implemented.");
        }
    }

    private void ExecuteX87Memory(byte opcode, int operation, Operand operand, bool format32)
    {
        if (opcode is 0xd8 or 0xdc)
        {
            int bytes = opcode == 0xd8 ? 4 : 8;
            ulong encoding = ReadLinearValue(ResolveOperandAddress(operand, bytes, write: false), bytes);
            if (TryDecodeIeeeFloat(encoding, bytes == 4 ? 23 : 52, bytes == 4 ? 8 : 11, out Extended80 value))
            {
                if (operation is 2 or 3)
                    CompareX87Value(value, unordered: false, integerFlags: false, pops: operation == 3 ? 1 : 0);
                else
                    ApplyX87Arithmetic(0, value, DecodeX87Operation(operation, destinationIsTop: true), pop: false);
            }
            return;
        }

        switch ((opcode, operation))
        {
            case (0xd9, 0): // FLD m32fp
                LoadIeeeFloat(ReadOperand(operand, 4), 23, 8);
                break;
            case (0xdd, 0): // FLD m64fp
                LoadIeeeFloat(ReadLinearValue(ResolveOperandAddress(operand, 8, write: false), 8), 52, 11);
                break;
            case (0xdb, 5): // FLD m80fp
                uint sourceAddress = ResolveOperandAddress(operand, 10, write: false);
                ulong significand = ReadLinearValue(sourceAddress, 8);
                ushort signExponent = (ushort)ReadLinear(unchecked(sourceAddress + 8), 2);
                x87.Push(new Extended80(significand, signExponent));
                break;
            case (0xdb, 7): // FSTP m80fp
                uint destinationAddress = ResolveOperandAddress(operand, 10, write: true);
                if (x87.ReadRegister(0, out Extended80 value))
                {
                    // Check both pages before writing a split extended operand.
                    if ((Cr0 & PagingEnable) != 0 && (destinationAddress & PageMask) > PageMask - 9)
                    {
                        WalkPages(destinationAddress, write: true);
                        WalkPages(unchecked(destinationAddress + 9), write: true);
                    }
                    WriteLinear(destinationAddress, 8, value.Significand);
                    WriteLinear(unchecked(destinationAddress + 8), 2, value.SignExponent);
                    x87.Pop();
                }
                x87.SetCondition1(false);
                break;
            case (0xd9, 4) or (0xdd, 4): // FLDENV / FRSTOR
                LoadX87Environment(operand, format32, restoreRegisters: opcode == 0xdd);
                break;
            case (0xd9, 6) or (0xdd, 6): // FNSTENV / FNSAVE
                SaveX87Environment(operand, format32, saveRegisters: opcode == 0xdd);
                break;
            case (0xd9, 5): // FLDCW
                x87.LoadControl((ushort)ReadOperand(operand, 2));
                break;
            case (0xd9, 7): // FNSTCW
                WriteOperand(operand, 2, x87.Control);
                break;
            case (0xdd, 7): // FNSTSW m16
                WriteOperand(operand, 2, x87.Status);
                break;
            default:
                throw new NotSupportedException($"x87 memory encoding {opcode:X2} /{operation} is not implemented.");
        }
    }

    private void LoadIeeeFloat(ulong encoding, int fractionBits, int exponentBits)
    {
        if (TryDecodeIeeeFloat(encoding, fractionBits, exponentBits, out Extended80 value))
            x87.Push(value);
    }

    private bool TryDecodeIeeeFloat(ulong encoding, int fractionBits, int exponentBits, out Extended80 value)
    {
        value = Extended80.FromIeee(encoding, fractionBits, exponentBits, out bool denormal, out bool signalling);
        if (signalling)
            return x87.Signal(X87State.Invalid);
        if (denormal)
            return x87.Signal(X87State.Denormal);
        return true;
    }

    private static X87Operation DecodeX87Operation(int operation, bool destinationIsTop) => operation switch
    {
        0 => X87Operation.Add,
        1 => X87Operation.Multiply,
        4 => destinationIsTop ? X87Operation.Subtract : X87Operation.ReverseSubtract,
        5 => destinationIsTop ? X87Operation.ReverseSubtract : X87Operation.Subtract,
        6 => destinationIsTop ? X87Operation.Divide : X87Operation.ReverseDivide,
        7 => destinationIsTop ? X87Operation.ReverseDivide : X87Operation.Divide,
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };

    private void ApplyX87Arithmetic(int destination, Extended80 source, X87Operation operation, bool pop)
    {
        if (!x87.ReadRegister(destination, out Extended80 left))
            return;

        bool invalidInput = left.IsUnsupported || source.IsUnsupported || left.IsSignallingNaN || source.IsSignallingNaN;
        if (!invalidInput && (left.IsDenormal || source.IsDenormal) && !x87.Signal(X87State.Denormal))
            return;

        X87Result result = Extended80Math.Calculate(operation, left, source, x87.Control);
        if (result.Exceptions != 0 && !x87.Signal(result.Exceptions) &&
            (result.Exceptions & (X87State.Invalid | Extended80Math.ZeroDivide)) != 0)
            return;

        x87.WriteRegister(destination, result.Value);
        x87.SetCondition1(result.RoundedUp);
        if (pop)
            x87.Pop();
    }

    private void CompareX87Registers(int index, bool unordered, bool integerFlags, int pops)
    {
        if (x87.ReadRegister(index, out Extended80 source))
            CompareX87Value(source, unordered, integerFlags, pops);
    }

    private void CompareX87Value(Extended80 source, bool unordered, bool integerFlags, int pops)
    {
        if (!x87.ReadRegister(0, out Extended80 left))
            return;

        bool anyNaN = left.IsNaN || source.IsNaN;
        bool invalid = left.IsUnsupported || source.IsUnsupported || left.IsSignallingNaN ||
            source.IsSignallingNaN || (!unordered && anyNaN);
        if (invalid && !x87.Signal(X87State.Invalid))
            return;
        if (!invalid && !anyNaN && (left.IsDenormal || source.IsDenormal) && !x87.Signal(X87State.Denormal))
            return;

        int comparison = invalid || anyNaN ? 2 : Extended80Math.Compare(left, source);
        if (integerFlags)
        {
            EFlags &= ~ArithmeticFlags;
            if (comparison == 2)
                EFlags |= Zero | Parity | Carry;
            else if (comparison < 0)
                EFlags |= Carry;
            else if (comparison == 0)
                EFlags |= Zero;
            x87.SetCondition1(false);
        }
        else
        {
            x87.SetComparison(comparison);
        }

        for (int i = 0; i < pops; i++)
            x87.Pop();
    }
}
