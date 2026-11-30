namespace Turtel.X86;

internal sealed class X87State
{
    private const ushort Empty = 3;
    private const ushort StackFault = 0x0040;
    private const ushort ErrorSummary = 0x0080;
    private const ushort Condition1 = 0x0200;
    private const ushort Busy = 0x8000;
    private const ushort ExceptionBits = 0x003f;

    internal const ushort Invalid = 0x01;
    internal const ushort Denormal = 0x02;

    private readonly Extended80[] registers = new Extended80[8];

    public ushort Control { get; private set; }
    public ushort Status { get; private set; }
    public ushort Tags { get; private set; }
    public bool ExceptionPending => (Status & ErrorSummary) != 0;
    public ReadOnlySpan<Extended80> Storage => registers;

    private int Top => (Status >> 11) & 7;

    public void Reset()
    {
        Array.Clear(registers);
        Control = 0x0040;
        Status = 0;
        Tags = 0x5555;
    }

    public void Initialize()
    {
        Control = 0x037f;
        Status = 0;
        Tags = 0xffff;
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

    public void SetComparison(int comparison)
    {
        const ushort Condition0 = 0x0100;
        const ushort Condition2 = 0x0400;
        const ushort Condition3 = 0x4000;
        Status &= unchecked((ushort)~(Condition0 | Condition1 | Condition2 | Condition3));
        if (comparison == 2)
            Status |= Condition0 | Condition2 | Condition3; // Unordered.
        else if (comparison < 0)
            Status |= Condition0;
        else if (comparison == 0)
            Status |= Condition3;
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
