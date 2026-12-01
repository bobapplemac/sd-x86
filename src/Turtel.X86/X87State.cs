namespace Turtel.X86;

internal sealed class X87State
{
    private const ushort Empty = 3;
    private const ushort StackFault = 0x0040;
    private const ushort ErrorSummary = 0x0080;
    private const ushort Condition1 = 0x0200;
    private const ushort Condition2 = 0x0400;
    private const ushort Busy = 0x8000;
    private const ushort ExceptionBits = 0x003f;

    internal const ushort Invalid = 0x01;
    internal const ushort Denormal = 0x02;

    private readonly Extended80[] registers = new Extended80[8];

    public ushort Control { get; private set; }
    public ushort Status { get; private set; }
    public ushort Tags { get; private set; }
    public X87Pointer InstructionPointer { get; set; }
    public X87Pointer DataPointer { get; set; }
    public ushort LastOpcode { get; set; }
    public bool ExceptionPending => (Status & ErrorSummary) != 0;
    public ReadOnlySpan<Extended80> Storage => registers;

    private int Top => (Status >> 11) & 7;

    public void Reset()
    {
        Array.Clear(registers);
        Control = 0x0040;
        Status = 0;
        Tags = 0x5555;
        InstructionPointer = DataPointer = default;
        LastOpcode = 0;
    }

    public void Initialize()
    {
        Control = 0x037f;
        Status = 0;
        Tags = 0xffff;
        InstructionPointer = DataPointer = default;
        LastOpcode = 0;
    }

    public Extended80 ReadRawRegister(int logicalIndex) => registers[(Top + logicalIndex) & 7];

    public void RestoreRegisters(ushort status, ReadOnlySpan<Extended80> saved)
    {
        int top = (status >> 11) & 7;
        for (int i = 0; i < registers.Length; i++)
            registers[(top + i) & 7] = saved[i];
    }

    public void RestoreStatus(ushort control, ushort status, ushort tags)
    {
        Status = status;
        LoadControl(control);
        for (int i = 0; i < registers.Length; i++)
        {
            bool empty = ((tags >> (i * 2)) & 3) == Empty;
            SetTag(i, empty ? Empty : registers[i].Tag);
        }
    }

    public void LoadControl(ushort value)
    {
        Control = (ushort)((value & 0x1f3f) | 0x40);
        UpdateExceptionSummary();
    }

    public void ClearExceptions() => Status &= unchecked((ushort)~(ExceptionBits | StackFault | ErrorSummary | Busy));

    public bool Signal(ushort exception)
    {
        Status |= exception;
        UpdateExceptionSummary();
        return (Control & exception) == exception;
    }

    public void SetCondition1(bool value)
    {
        if (value)
            Status |= Condition1;
        else
            Status &= unchecked((ushort)~Condition1);
    }

    public void SetCondition2(bool value)
    {
        if (value)
            Status |= Condition2;
        else
            Status &= unchecked((ushort)~Condition2);
    }

    public void SetComparison(int comparison) =>
        SetConditions(comparison switch { 2 => 7, < 0 => 1, 0 => 4, _ => 0 }, condition1: false);

    public void SetConditions(int codes, bool condition1)
    {
        // The input packs C3, C2 and C0 in its three low bits.
        const ushort Condition0 = 0x0100;
        const ushort Condition3 = 0x4000;
        Status &= unchecked((ushort)~(Condition0 | Condition1 | Condition2 | Condition3));
        if ((codes & 1) != 0)
            Status |= Condition0;
        if ((codes & 2) != 0)
            Status |= Condition2;
        if ((codes & 4) != 0)
            Status |= Condition3;
        if (condition1)
            Status |= Condition1;
    }

    public bool ReadRegister(int logicalIndex, out Extended80 value)
    {
        int index = (Top + logicalIndex) & 7;
        if (ReadTag(index) != Empty)
        {
            value = registers[index];
            return true;
        }

        Status |= StackFault;
        SetCondition1(false);
        value = Extended80.Indefinite;
        return Signal(Invalid);
    }

    public bool IsEmpty(int logicalIndex) => ReadTag((Top + logicalIndex) & 7) == Empty;

    public void WriteRegister(int logicalIndex, Extended80 value)
    {
        int index = (Top + logicalIndex) & 7;
        registers[index] = value;
        SetTag(index, value.Tag);
    }

    public void Push(Extended80 value)
    {
        int index = (Top - 1) & 7;
        if (ReadTag(index) != Empty)
        {
            Status |= StackFault;
            SetCondition1(true);
            if (!Signal(Invalid))
                return;
            value = Extended80.Indefinite;
        }
        else
        {
            SetCondition1(false);
        }

        SetTop(index);
        WriteRegister(0, value);
    }

    public void Free(int logicalIndex) => SetTag((Top + logicalIndex) & 7, Empty);

    public void Pop()
    {
        Free(0);
        SetTop((Top + 1) & 7);
    }

    public void AdjustTop(int displacement)
    {
        SetTop((Top + displacement) & 7);
        SetCondition1(false);
    }

    private ushort ReadTag(int index) => (ushort)((Tags >> (index * 2)) & 3);

    private void SetTag(int index, ushort tag)
    {
        int shift = index * 2;
        Tags = (ushort)((Tags & ~(3 << shift)) | (tag << shift));
    }

    private void SetTop(int value) => Status = (ushort)((Status & ~0x3800) | (value << 11));

    private void UpdateExceptionSummary()
    {
        if ((Status & ExceptionBits & ~Control) != 0)
            Status |= ErrorSummary | Busy;
        else
            Status &= unchecked((ushort)~(ErrorSummary | Busy));
    }
}

internal readonly record struct X87Pointer(uint Offset, ushort Selector, uint Linear);
