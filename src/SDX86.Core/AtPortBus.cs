using Turtel.X86;

namespace SDX86.Core;

public sealed class AtPortBus : IPortBus
{
    private readonly BoardMemory memory;
    private readonly Uart16550A com1 = new();
    private bool resetRequested;

    public AtPortBus(BoardMemory memory)
    {
        ArgumentNullException.ThrowIfNull(memory);
        this.memory = memory;
    }

    public Pic8259Pair Pic { get; } = new();
    public ulong? NextSerialEvent => com1.NextEvent;

    public void AdvanceTo(ulong tick)
    {
        com1.AdvanceTo(tick);
        UpdateSerialIrq();
    }

    public void ReceiveSerialByte(byte value)
    {
        com1.ReceiveByte(value);
        UpdateSerialIrq();
    }

    public bool TryReadSerialOutput(out byte value) => com1.TryReadOutput(out value);

    public uint Read(ushort port, int bytes) => bytes switch
    {
        1 => ReadByte(port),
        2 => ushort.MaxValue,
        4 => uint.MaxValue,
        _ => throw new ArgumentOutOfRangeException(nameof(bytes))
    };

    public void Write(ushort port, int bytes, uint value)
    {
        if (bytes is 2 or 4)
            return;
        if (bytes != 1)
            throw new ArgumentOutOfRangeException(nameof(bytes));

        switch (port)
        {
            case 0x20 or 0x21 or 0xa0 or 0xa1:
                Pic.WritePort(port, (byte)value);
                break;
            case >= 0x3f8 and <= 0x3ff:
                com1.Write(port - 0x3f8, (byte)value);
                UpdateSerialIrq();
                break;
            case 0x92:
                memory.A20Enabled = (value & 2) != 0;
                resetRequested |= (value & 1) != 0;
                break;
        }
    }

    public bool ConsumeResetRequest()
    {
        bool requested = resetRequested;
        resetRequested = false;
        return requested;
    }

    private byte ReadByte(ushort port) => port switch
    {
        0x20 or 0x21 or 0xa0 or 0xa1 => Pic.ReadPort(port),
        >= 0x3f8 and <= 0x3ff => ReadSerialRegister(port - 0x3f8),
        0x92 => memory.A20Enabled ? (byte)2 : (byte)0,
        _ => byte.MaxValue
    };

    private byte ReadSerialRegister(int register)
    {
        byte value = com1.Read(register);
        UpdateSerialIrq();
        return value;
    }

    private void UpdateSerialIrq() => Pic.SetIrq(4, com1.Out2 && com1.InterruptPending);
}
