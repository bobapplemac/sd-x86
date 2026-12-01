using Turtel.X86;

namespace SDX86.Core;

public sealed class AtPortBus : IPortBus
{
    private readonly BoardMemory memory;
    private readonly Uart16550A com1 = new();
    private readonly Pit8254 pit;
    private readonly Rtc146818 rtc;
    private byte rtcAddress;
    private byte speakerControl;
    private bool resetRequested;
    private bool serialIrq;
    private bool floatingPointError;

    public AtPortBus(BoardMemory memory, DateTime? utcEpoch = null)
    {
        ArgumentNullException.ThrowIfNull(memory);
        this.memory = memory;
        pit = new Pit8254(asserted => Pic.SetIrq(0, asserted));
        rtc = new Rtc146818(asserted => Pic.SetIrq(8, asserted), utcEpoch);
    }

    public Pic8259Pair Pic { get; } = new();
    internal bool IgnoreFloatingPointError { get; private set; }
    public bool SerialInputReady => com1.InputReady;
    public bool NmiMasked => (rtcAddress & 0x80) != 0;
    public ulong? NextEvent
    {
        get
        {
            ulong? next = pit.NextEvent;
            if (rtc.NextEvent is ulong rtcTick && (next is null || rtcTick < next))
                next = rtcTick;
            if (com1.NextEvent is ulong serialTick && (next is null || serialTick < next))
                next = serialTick;
            return next;
        }
    }

    public void AdvanceTo(ulong tick)
    {
        pit.AdvanceTo(tick);
        rtc.AdvanceTo(tick);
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
            case >= 0x40 and <= 0x43:
                pit.Write(port - 0x40, (byte)value);
                break;
            case 0x61:
                speakerControl = (byte)(value & 3);
                pit.SetSpeakerGate((speakerControl & 1) != 0);
                break;
            case 0x70:
                rtcAddress = (byte)value;
                break;
            case 0x71:
                rtc.Write(rtcAddress & 0x7f, (byte)value);
                break;
            case >= 0x3f8 and <= 0x3ff:
                com1.Write(port - 0x3f8, (byte)value);
                UpdateSerialIrq();
                break;
            case 0xf0:
                Pic.SetIrq(13, asserted: false);
                IgnoreFloatingPointError = floatingPointError;
                break;
            case 0x92:
                memory.A20Enabled = (value & 2) != 0;
                resetRequested |= (value & 1) != 0;
                break;
        }
    }

    internal void UpdateFloatingPointError(bool active)
    {
        if (active && !floatingPointError)
            Pic.SetIrq(13, asserted: true);
        if (!active)
            IgnoreFloatingPointError = false;
        floatingPointError = active;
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
        >= 0x40 and <= 0x43 => pit.Read(port - 0x40),
        0x61 => (byte)(speakerControl | (pit.RefreshOutput ? 0x10 : 0) | (pit.SpeakerOutput ? 0x20 : 0)),
        0x70 => rtcAddress,
        0x71 => rtc.Read(rtcAddress & 0x7f),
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

    private void UpdateSerialIrq()
    {
        bool asserted = com1.Out2 && com1.InterruptPending;
        if (serialIrq != asserted)
        {
            serialIrq = asserted;
            Pic.SetIrq(4, asserted);
        }
    }
}
