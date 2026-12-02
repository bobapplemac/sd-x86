namespace Turtel.X86;

public sealed partial class Processor
{
    private const uint MonitorCoprocessor = 1 << 1;
    private const uint EmulateCoprocessor = 1 << 2;
    private const uint TaskSwitched = 1 << 3;
    private const uint NativeFloatingPointExceptions = 1 << 5;

    private readonly X87State x87 = new();
    private bool ignoreLegacyFloatingPointError;

    public bool WaitingForFloatingPoint { get; private set; }
    public bool LegacyFloatingPointError => x87.ExceptionPending && (Cr0 & NativeFloatingPointExceptions) == 0;

    public void SetLegacyFloatingPointErrorIgnored(bool value)
    {
        ignoreLegacyFloatingPointError = value;
        if (value)
            WaitingForFloatingPoint = false;
    }

    private void ResetFloatingPoint()
    {
        WaitingForFloatingPoint = false;
        ignoreLegacyFloatingPointError = false;
        x87.Reset();
    }

    public ushort FpuControlWord => x87.Control;
    public ushort FpuStatusWord => x87.Status;
    public ushort FpuTagWord => x87.Tags;
    public ReadOnlySpan<Extended80> FpuRegisters => x87.Storage;

    private bool WaitForFloatingPoint()
    {
        if ((Cr0 & (MonitorCoprocessor | TaskSwitched)) == (MonitorCoprocessor | TaskSwitched))
            throw new CpuFault(7, null, "FWAIT encountered CR0.MP and CR0.TS.");
        return CanExecuteWaitingFloatingPointInstruction();
    }

    private bool CanExecuteWaitingFloatingPointInstruction()
    {
        if (!x87.ExceptionPending)
            return true;
        if ((Cr0 & NativeFloatingPointExceptions) != 0)
            throw new CpuFault(16, null, "Pending native x87 exception.");
        if (ignoreLegacyFloatingPointError)
            return true;

        WaitingForFloatingPoint = true;
        return false;
    }

    private bool ExecuteX87(byte opcode, int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        Operand operand = DecodeOperand(modRm, address32, segmentOverride, ref next);
        if ((Cr0 & (EmulateCoprocessor | TaskSwitched)) != 0)
            throw new CpuFault(7, null, "An x87 instruction encountered CR0.EM or CR0.TS.");

        int operation = (modRm >> 3) & 7;
        if (!operand.IsRegister && operation == 1 && opcode is 0xdb or 0xdd or 0xdf)
            throw new CpuFault(6, null, "FISTTP requires SSE3.");

        bool noWait = operand.IsRegister
            ? (opcode == 0xdb && modRm is >= 0xe0 and <= 0xe4) || (opcode == 0xdf && modRm == 0xe0)
            : operation is 6 or 7 && opcode is 0xd9 or 0xdd;
        if (!noWait && !CanExecuteWaitingFloatingPointInstruction())
            return false;

        if (operand.IsRegister)
            ExecuteX87Register(opcode, modRm);
        else
            ExecuteX87Memory(opcode, operation, operand, format32: operandBytes == 4);

        bool control = operand.IsRegister
            ? noWait
            : (opcode == 0xd9 && operation >= 4) || (opcode == 0xdd && operation is 4 or 6 or 7);
        if (!control)
            RecordX87Pointers(opcode, modRm, operand);
        return true;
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
            case (0xd8 or 0xdc, >= 0xd0 and <= 0xdf) or (0xde, >= 0xd0 and <= 0xd7): // FCOM, FCOMP
                CompareX87Registers(index, unordered: false, integerFlags: false, pops: opcode == 0xde || modRm >= 0xd8 ? 1 : 0);
                break;
            case (0xdd, >= 0xe0 and <= 0xef): // FUCOM, FUCOMP
                CompareX87Registers(index, unordered: true, integerFlags: false, pops: modRm < 0xe8 ? 0 : 1);
                break;
            case (0xde, 0xd9) or (0xda, 0xe9): // FCOMPP, FUCOMPP
                CompareX87Registers(1, unordered: opcode == 0xda, integerFlags: false, pops: 2);
                break;
            case (0xda or 0xdb, >= 0xc0 and <= 0xdf): // FCMOVcc
                ConditionalX87Move(opcode, operation, index);
                break;
            case (0xdb or 0xdf, >= 0xe8 and <= 0xf7): // FCOMI/FUCOMI and the pop forms
                CompareX87Registers(index, unordered: modRm < 0xf0, integerFlags: true, pops: opcode == 0xdf ? 1 : 0);
                break;
            case (0xdb, 0xe0 or 0xe1 or 0xe4): // Obsolete coprocessor controls.
                break;
            case (0xdb, 0xe2): // FNCLEX
                x87.ClearExceptions();
                break;
            case (0xdb, 0xe3): // FNINIT
                x87.Initialize();
                break;
            case (0xdf, 0xe0): // FNSTSW AX
                WriteRegister(EaxRegister, 2, x87.Status);
                break;
            case (0xd9, 0xd0): // FNOP
                break;
            case (0xd9, 0xe4): // FTST
                CompareX87Value(default, unordered: false, integerFlags: false, pops: 0);
                break;
            case (0xd9, 0xe5): // FXAM
                ExamineX87Value();
                break;
            case (0xd9, >= 0xe8 and <= 0xee): // FLD constant
                LoadX87Constant(modRm);
                break;
            case (0xd9, 0xf0 or 0xf1 or 0xf3 or 0xf9): // F2XM1 / FYL2X / FPATAN / FYL2XP1
                ExecuteX87Logarithmic(modRm);
                break;
            case (0xd9, 0xf2 or 0xfb or 0xfe or 0xff): // FPTAN / FSINCOS / FSIN / FCOS
                ExecuteX87Trigonometric(modRm);
                break;
            case (0xd9, 0xf4): // FXTRACT
                ExtractX87Exponent();
                break;
            case (0xd9, 0xf5 or 0xf8): // FPREM1 / FPREM
                ReduceX87Remainder(nearest: modRm == 0xf5);
                break;
            case (0xd9, 0xfd): // FSCALE
                ScaleX87Value();
                break;
            case (0xd9, 0xfa): // FSQRT
                if (x87.ReadRegister(0, out Extended80 radicand) &&
                    (!radicand.IsDenormal || radicand.Negative || x87.Signal(X87State.Denormal)))
                {
                    X87Result root = Extended80Math.SquareRoot(radicand, x87.Control);
                    x87.SetCondition1(root.RoundedUp);
                    if (x87.Signal(root.Exceptions) || root.Exceptions == Extended80Math.Precision)
                        x87.WriteRegister(0, root.Value);
                }
                break;
            case (0xd9, 0xfc): // FRNDINT
                if (x87.ReadRegister(0, out Extended80 original) &&
                    (!original.IsDenormal || x87.Signal(X87State.Denormal)))
                {
                    X87Result rounded = Extended80Math.RoundToInteger(original, x87.Control);
                    x87.SetCondition1(rounded.RoundedUp);
                    if (x87.Signal(rounded.Exceptions) || rounded.Exceptions == Extended80Math.Precision)
                        x87.WriteRegister(0, rounded.Value);
                }
                break;
            case (0xd9, 0xf6 or 0xf7): // FDECSTP / FINCSTP
                x87.AdjustTop(modRm == 0xf6 ? -1 : 1);
                break;
            case (0xd9, >= 0xc0 and <= 0xc7): // FLD ST(i)
                if (x87.ReadRegister(index, out Extended80 loaded))
                    x87.Push(loaded);
                break;
            case (0xd9 or 0xdd or 0xdf, >= 0xc8 and <= 0xcf): // FXCH ST(i)
                if (x87.ReadRegister(0, out Extended80 top) && x87.ReadRegister(index, out Extended80 other))
                {
                    x87.WriteRegister(0, other);
                    x87.WriteRegister(index, top);
                }
                x87.SetCondition1(false);
                break;
            case (0xdd or 0xdf, >= 0xc0 and <= 0xc7): // FFREE / FFREEP ST(i)
                x87.Free(index);
                if (opcode == 0xdf)
                    x87.Pop();
                break;
            case (0xdd or 0xdf, >= 0xd0 and <= 0xdf): // FST / FSTP ST(i)
                if (x87.ReadRegister(0, out Extended80 stored))
                {
                    x87.WriteRegister(index, stored);
                    if (opcode == 0xdf || modRm >= 0xd8)
                        x87.Pop();
                }
                x87.SetCondition1(false);
                break;
            case (0xd9, >= 0xd8 and <= 0xdf): // FSTP alias without a stack-underflow exception.
                if (!x87.IsEmpty(0))
                    x87.WriteRegister(index, x87.ReadRawRegister(0));
                x87.Pop();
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
                throw new CpuFault(6, null, $"Reserved x87 register encoding {opcode:X2} {modRm:X2}.");
        }
    }

    private void ExecuteX87Memory(byte opcode, int operation, Operand operand, bool format32)
    {
        if (opcode is 0xd8 or 0xdc)
        {
            int bytes = opcode == 0xd8 ? 4 : 8;
            ulong encoding = ReadDataValue(ResolveOperandLinearAddress(operand, bytes, write: false), bytes);
            int fractionBits = bytes == 4 ? 23 : 52;
            int exponentBits = bytes == 4 ? 8 : 11;
            if (operation is 2 or 3)
            {
                if (TryDecodeIeeeFloat(encoding, fractionBits, exponentBits, out Extended80 value))
                    CompareX87Value(value, unordered: false, integerFlags: false, pops: operation == 3 ? 1 : 0);
            }
            else
            {
                Extended80 value = Extended80.FromIeee(encoding, fractionBits, exponentBits,
                    out bool sourceDenormal, out bool signallingNaN);
                if (!signallingNaN || x87.Signal(X87State.Invalid))
                    ApplyX87Arithmetic(0, value, DecodeX87Operation(operation, destinationIsTop: true),
                        pop: false, sourceDenormal);
            }
            return;
        }

        if (opcode is 0xda or 0xde)
        {
            int bytes = opcode == 0xda ? 4 : 2;
            Extended80 value = Extended80Math.FromInteger(ReadX87Integer(operand, bytes));
            if (operation is 2 or 3)
                CompareX87Value(value, unordered: false, integerFlags: false, pops: operation == 3 ? 1 : 0);
            else
                ApplyX87Arithmetic(0, value, DecodeX87Operation(operation, destinationIsTop: true), pop: false);
            return;
        }

        switch ((opcode, operation))
        {
            case (0xd9, 0): // FLD m32fp
                LoadIeeeFloat(ReadOperand(operand, 4), 23, 8);
                break;
            case (0xdd, 0): // FLD m64fp
                LoadIeeeFloat(ReadDataValue(ResolveOperandLinearAddress(operand, 8, write: false), 8), 52, 11);
                break;
            case (0xd9 or 0xdd, 2 or 3): // FST / FSTP m32fp or m64fp
                StoreX87NarrowFloat(operand, opcode == 0xd9 ? 4 : 8, pop: operation == 3);
                break;
            case (0xdb, 0) or (0xdf, 0) or (0xdf, 5): // FILD
                int integerBytes = opcode == 0xdb ? 4 : operation == 0 ? 2 : 8;
                x87.Push(Extended80Math.FromInteger(ReadX87Integer(operand, integerBytes)));
                break;
            case (0xdb or 0xdf, 2 or 3) or (0xdf, 7): // FIST / FISTP
                int storeBytes = opcode == 0xdb ? 4 : operation == 7 ? 8 : 2;
                StoreX87Integer(operand, storeBytes, pop: operation != 2);
                break;
            case (0xdf, 4): // FBLD
                LoadPackedDecimal(operand);
                break;
            case (0xdf, 6): // FBSTP
                StorePackedDecimal(operand);
                break;
            case (0xdb, 5): // FLD m80fp
                uint sourceAddress = ResolveOperandLinearAddress(operand, 10, write: false);
                CheckDataAlignment(sourceAddress, 10, write: false, boundary: 8);
                ulong significand = ReadDataValue(sourceAddress, 8);
                ushort signExponent = (ushort)ReadData(unchecked(sourceAddress + 8), 2);
                x87.Push(new Extended80(significand, signExponent));
                break;
            case (0xdb, 7): // FSTP m80fp
                uint destinationAddress = ResolveOperandLinearAddress(operand, 10, write: true);
                ValidateX87Store(destinationAddress, 10);
                if (x87.ReadRegister(0, out Extended80 value))
                {
                    WriteData(destinationAddress, 8, value.Significand);
                    WriteData(unchecked(destinationAddress + 8), 2, value.SignExponent);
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
                throw new CpuFault(6, null, $"Reserved x87 memory encoding {opcode:X2} /{operation}.");
        }
    }

    private long ReadX87Integer(Operand source, int bytes)
    {
        ulong encoded = ReadDataValue(ResolveOperandLinearAddress(source, bytes, write: false), bytes);
        return bytes switch
        {
            2 => unchecked((short)encoded),
            4 => unchecked((int)encoded),
            _ => unchecked((long)encoded)
        };
    }

    private void StoreX87Integer(Operand operand, int bytes, bool pop)
    {
        uint address = ResolveOperandLinearAddress(operand, bytes, write: true);
        ValidateX87Store(address, bytes);
        if (!x87.ReadRegister(0, out Extended80 value))
            return;

        (ulong encoding, ushort exceptions, bool roundedUp) = Extended80Math.ToInteger(value, bytes * 8, x87.Control);
        x87.SetCondition1(roundedUp);
        if (!x87.Signal(exceptions) && exceptions != Extended80Math.Precision)
            return;
        WriteData(address, bytes, encoding);
        if (pop)
            x87.Pop();
    }

    private void StoreX87NarrowFloat(Operand operand, int bytes, bool pop)
    {
        uint address = ResolveOperandLinearAddress(operand, bytes, write: true);
        ValidateX87Store(address, bytes);
        if (!x87.ReadRegister(0, out Extended80 value))
            return;

        (ulong encoding, ushort exceptions, bool roundedUp) = Extended80Math.ToIeee(
            value, bytes == 4 ? 23 : 52, bytes == 4 ? 8 : 11, x87.Control);
        x87.SetCondition1(roundedUp);
        if (!x87.Signal(exceptions) && (exceptions & ~Extended80Math.Precision & ~x87.Control) != 0)
            return;
        WriteData(address, bytes, encoding);
        if (pop)
            x87.Pop();
    }

    private void ValidateX87Store(uint address, int bytes, int boundary = 0)
    {
        CheckDataAlignment(address, bytes, write: true, boundary: boundary);
        ProbeLinearRange(address, bytes, write: true);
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

    private void ApplyX87Arithmetic(int destination, Extended80 source, X87Operation operation, bool pop,
        bool sourceDenormal = false)
    {
        if (!x87.ReadRegister(destination, out Extended80 left))
            return;

        // Unsupported encodings and either kind of NaN take precedence over denormal operands.
        bool specialInput = left.IsUnsupported || source.IsUnsupported || left.IsNaN || source.IsNaN;
        if (!specialInput && (left.IsDenormal || source.IsDenormal || sourceDenormal) &&
            !x87.Signal(X87State.Denormal))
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
