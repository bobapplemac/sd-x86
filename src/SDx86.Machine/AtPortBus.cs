using System.Diagnostics.CodeAnalysis;
using Turtel.x86;

namespace SDx86.Machine;

public sealed class AtPortBus : IPortBus
{
    private readonly BoardMemory memory;
    private readonly Uart16550A com1 = new();
    private readonly Pit8254 pit;
    private readonly Rtc146818 rtc;
    private readonly AtaPioChannel? ata;
    private readonly Ne2000? ethernet;
    private byte rtcAddress;
    private byte speakerControl;
    private bool resetRequested;
    private bool serialIrq;
    private bool floatingPointError;

    public AtPortBus(BoardMemory memory, DateTime? utcEpoch = null, IAtaDisk? disk = null,
        bool enableEthernet = false, ReadOnlySpan<byte> ethernetAddress = default)
    {
        ArgumentNullException.ThrowIfNull(memory);
        this.memory = memory;
        pit = new Pit8254(asserted => Pic.SetIrq(0, asserted));
        rtc = new Rtc146818(asserted => Pic.SetIrq(8, asserted), utcEpoch);
        WriteCmosWord(0x15, (ushort)(BoardMemory.ConventionalRamEnd / 1024));
        ushort extendedKiB = (ushort)Math.Min((memory.RamEnd - BoardMemory.ExtendedRamBase) / 1024, ushort.MaxValue);
        WriteCmosWord(0x17, extendedKiB);
        WriteCmosWord(0x30, extendedKiB);
        const ulong sixteenMiB = 16 * 1024 * 1024;
        if (memory.RamEnd > sixteenMiB)
            WriteCmosWord(0x34, (ushort)((memory.RamEnd - sixteenMiB) / (64 * 1024)));
        if (disk is not null)
            ata = new AtaPioChannel(disk, asserted => Pic.SetIrq(14, asserted));
        if (enableEthernet)
            ethernet = new Ne2000(asserted => Pic.SetIrq(Ne2000.InterruptRequest, asserted), ethernetAddress);
    }

    private void WriteCmosWord(int index, ushort value)
    {
        rtc.Write(index, (byte)value);
        rtc.Write(index + 1, (byte)(value >> 8));
    }

    public Pic8259Pair Pic { get; } = new();
    internal bool IgnoreFloatingPointError { get; private set; }
    public bool SerialInputReady => com1.InputReady;
    public bool NmiMasked => (rtcAddress & 0x80) != 0;
    public ulong? NextEvent => NextDeviceEvent(pit.NextEvent);
    public ulong? NextWakeEvent => NextDeviceEvent(pit.NextIrqChannelEvent);

    private ulong? NextDeviceEvent(ulong? next)
    {
        if (rtc.NextEvent is ulong rtcTick && (next is null || rtcTick < next))
            next = rtcTick;
        if (com1.NextEvent is ulong serialTick && (next is null || serialTick < next))
            next = serialTick;
        if (ata?.NextEvent is ulong diskTick && (next is null || diskTick < next))
            next = diskTick;
        return next;
    }

    public void AdvanceTo(ulong tick) => AdvanceTo(tick, coalescePitPeriods: false);

    internal void AdvanceTo(ulong tick, bool coalescePitPeriods)
    {
        pit.AdvanceTo(tick, coalescePitPeriods);
        rtc.AdvanceTo(tick);
        com1.AdvanceTo(tick);
        UpdateSerialIrq();
        ata?.AdvanceTo(tick);
    }

    public void ReceiveSerialByte(byte value)
    {
        com1.ReceiveByte(value);
        UpdateSerialIrq();
    }

    public bool TryReadSerialOutput(out byte value) => com1.TryReadOutput(out value);

    public void ReceiveEthernetFrame(ReadOnlySpan<byte> frame) => ethernet?.Receive(frame);

    public bool TryReadEthernetFrame([NotNullWhen(true)] out byte[]? frame)
    {
        if (ethernet is not null)
            return ethernet.TryReadFrame(out frame);
        frame = null;
        return false;
    }

    public uint Read(ushort port, int bytes)
    {
        if (bytes is not (1 or 2 or 4))
            throw new ArgumentOutOfRangeException(nameof(bytes));
        if (ata is not null && port is (>= 0x1f0 and <= 0x1f7) or 0x3f6)
            return ata.Read(port, bytes);
        if (ethernet is not null && port is >= Ne2000.BasePort and < Ne2000.BasePort + 32)
            return ethernet.Read(port - Ne2000.BasePort, bytes);
        return bytes switch { 1 => ReadByte(port), 2 => ushort.MaxValue, _ => uint.MaxValue };
    }

    public void Write(ushort port, int bytes, uint value)
    {
        if (bytes is not (1 or 2 or 4))
            throw new ArgumentOutOfRangeException(nameof(bytes));
        if (ata is not null && port is (>= 0x1f0 and <= 0x1f7) or 0x3f6)
        {
            ata.Write(port, bytes, value);
            return;
        }
        if (ethernet is not null && port is >= Ne2000.BasePort and < Ne2000.BasePort + 32)
        {
            ethernet.Write(port - Ne2000.BasePort, bytes, value);
            return;
        }
        if (bytes is 2 or 4)
            return;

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
