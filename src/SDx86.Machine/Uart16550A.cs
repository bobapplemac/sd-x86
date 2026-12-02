namespace SDx86.Machine;

/// <summary>A 16550A-compatible UART with register-level FIFOs and virtual character timing.</summary>
public sealed class Uart16550A
{
    public const uint BoardClockHz = AtMachine.ClockRate;

    private const byte DataReady = 0x01;
    private const byte OverrunError = 0x02;
    private const byte CharacterErrors = 0x1c;
    private const byte HoldingEmpty = 0x20;
    private const byte TransmitterEmpty = 0x40;
    private const byte FifoError = 0x80;
    private const byte NoInterrupt = 0x01;
    private const byte TransmitterInterrupt = 0x02;
    private const byte ReceiveInterrupt = 0x04;
    private const byte LineStatusInterrupt = 0x06;
    private const byte TimeoutInterrupt = 0x0c;

    private readonly Queue<(byte Value, byte Errors)> receive = new();
    private readonly Queue<byte> transmit = new();
    private readonly Queue<byte> hostOutput = new();
    private ushort divisor;
    private byte interruptEnable;
    private byte lineControl;
    private byte modemControl;
    private byte modemDelta;
    private byte scratch;
    private bool fifo;
    private int receiveTrigger = 1;
    private bool overrun;
    private bool receiveHeadErrorsRead;
    private bool transmitterPending = true;
    private bool queuedTransmitPair;
    private byte shiftingByte;
    private bool shiftingBreak;
    private ulong now;
    private ulong? transmitCompleteAt;
    private ulong? transmitInterruptAt;
    private ulong? receiveTimeoutAt;

    public bool InterruptPending => InterruptId != NoInterrupt;
    public bool InputReady => divisor != 0 && !DivisorAccess && !Loopback && receive.Count < BufferCapacity;
    public bool Out2 => (modemControl & 0x08) != 0;

    public ulong? NextEvent
    {
        get
        {
            ulong? receiveEvent = receiveTimeoutAt > now && receive.Count < receiveTrigger ? receiveTimeoutAt : null;
            ulong? next = transmitCompleteAt;
            if (receiveEvent is ulong receiveDeadline && (next is null || receiveDeadline < next))
                next = receiveDeadline;
            if ((interruptEnable & 2) != 0 && transmitInterruptAt is ulong interruptDeadline &&
                (next is null || interruptDeadline < next))
                next = interruptDeadline;
            return next;
        }
    }

    private bool DivisorAccess => (lineControl & 0x80) != 0;
    private bool Loopback => (modemControl & 0x10) != 0;
    private int BufferCapacity => fifo ? 16 : 1;
    private int DataBits => (lineControl & 3) + 5;

    private byte ReceiveErrors => receive.TryPeek(out var head) && !receiveHeadErrorsRead ? head.Errors : (byte)0;

    private bool ReceiveTimeout => fifo && receive.Count != 0 && receiveTimeoutAt <= now;

    private byte InterruptId
    {
        get
        {
            if ((interruptEnable & 4) != 0 && (overrun || ReceiveErrors != 0))
                return LineStatusInterrupt;
            if ((interruptEnable & 1) != 0 && receive.Count >= receiveTrigger)
                return ReceiveInterrupt;
            if ((interruptEnable & 1) != 0 && ReceiveTimeout)
                return TimeoutInterrupt;
            if ((interruptEnable & 2) != 0 && transmitterPending)
                return TransmitterInterrupt;
            if ((interruptEnable & 8) != 0 && modemDelta != 0)
                return 0;
            return NoInterrupt;
        }
    }

    public byte Read(int register) => register switch
    {
        0 => DivisorAccess ? (byte)divisor : ReadReceiver(),
        1 => DivisorAccess ? (byte)(divisor >> 8) : interruptEnable,
        2 => ReadInterruptId(),
        3 => lineControl,
        4 => modemControl,
        5 => ReadLineStatus(),
        6 => ReadModemStatus(),
        7 => scratch,
        _ => throw new ArgumentOutOfRangeException(nameof(register))
    };

    public void Write(int register, byte value)
    {
        switch (register)
        {
            case 0 when DivisorAccess:
                divisor = (ushort)((divisor & 0xff00) | value);
                StartTransmitter();
                RestartReceiveTimeout();
                break;
            case 1 when DivisorAccess:
                divisor = (ushort)((divisor & 0xff) | (value << 8));
                StartTransmitter();
                RestartReceiveTimeout();
                break;
            case 0:
                transmitterPending = false;
                transmitInterruptAt = null;
                if (transmit.Count < BufferCapacity)
                    transmit.Enqueue((byte)(value & ((1 << DataBits) - 1)));
                if (transmit.Count >= 2)
                    queuedTransmitPair = true;
                StartTransmitter();
                break;
            case 1:
                if ((interruptEnable & 2) == 0 && (value & 2) != 0 && transmit.Count == 0 && transmitInterruptAt is null)
                    transmitterPending = true;
                interruptEnable = (byte)(value & 0x0f);
                break;
            case 2:
                WriteFifoControl(value);
                break;
            case 3:
                lineControl = value;
                RestartReceiveTimeout();
                break;
            case 4:
                WriteModemControl(value);
                break;
            case 5 or 6: // Status registers are read-only.
                break;
            case 7:
                scratch = value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(register));
        }
    }

    public void ReceiveByte(byte value, byte errors = 0)
    {
        if (!Loopback)
            StoreReceivedByte(value, errors);
    }

    public bool TryReadOutput(out byte value) => hostOutput.TryDequeue(out value);

    public void AdvanceTo(ulong tick)
    {
        if (tick < now)
            throw new ArgumentOutOfRangeException(nameof(tick), "Virtual time cannot go backwards.");

        while (transmitCompleteAt is ulong completeAt && completeAt <= tick)
        {
            now = completeAt;
            transmitCompleteAt = null;
            if (Loopback)
                StoreReceivedByte(shiftingBreak ? (byte)0 : shiftingByte, shiftingBreak ? (byte)0x18 : (byte)0);
            else
                hostOutput.Enqueue(shiftingBreak ? (byte)0 : shiftingByte);
            StartTransmitter();
        }
        if (transmitInterruptAt <= tick)
        {
            transmitInterruptAt = null;
            transmitterPending = true;
        }
        now = tick;
    }

    private void StartTransmitter()
    {
        ulong duration = CharacterTicks();
        if (transmitCompleteAt is not null || duration == 0 || !transmit.TryDequeue(out shiftingByte))
            return;

        shiftingBreak = (lineControl & 0x40) != 0;
        transmitCompleteAt = checked(now + duration);
        if (transmit.Count != 0)
            return;

        // The FIFO can be empty in LSR before its IRQ. Queueing two bytes together
        // bypasses the delay on the next empty transition.
        if (fifo && !queuedTransmitPair)
            transmitInterruptAt = checked(now + CharacterTicks(includeStop: false));
        else
            transmitterPending = true;
        queuedTransmitPair = false;
    }

    private void StoreReceivedByte(byte value, byte errors)
    {
        if (receive.Count >= BufferCapacity)
        {
            overrun = true;
            if (fifo)
                return; // A full FIFO retains queued characters.
            receive.Clear(); // Character mode overwrites the unread holding register.
            receiveHeadErrorsRead = false;
        }

        receive.Enqueue(((byte)(value & ((1 << DataBits) - 1)), (byte)(errors & CharacterErrors)));
        RestartReceiveTimeout();
    }

    private ulong CharacterTicks(bool includeStop = true)
    {
        int stopHalfBits = !includeStop ? 0 : (lineControl & 4) == 0 ? 2 : DataBits == 5 ? 3 : 4;
        int parityHalfBits = (lineControl & 8) != 0 ? 2 : 0;
        int halfBits = 2 + DataBits * 2 + parityHalfBits + stopHalfBits;
        const uint halfBitsPerSecond = 230_400;
        return ((ulong)BoardClockHz * divisor * (uint)halfBits + halfBitsPerSecond - 1) / halfBitsPerSecond;
    }

    private void RestartReceiveTimeout()
    {
        ulong characterTicks = CharacterTicks();
        receiveTimeoutAt = fifo && receive.Count > 0 && characterTicks != 0
            ? checked(now + 4 * characterTicks)
            : null;
    }

    private byte ReadReceiver()
    {
        if (!receive.TryDequeue(out var frame))
            return 0;

        receiveHeadErrorsRead = false;
        RestartReceiveTimeout();
        return frame.Value;
    }

    private byte ReadInterruptId()
    {
        byte id = InterruptId;
        if (id == TransmitterInterrupt)
            transmitterPending = false;
        return (byte)(id | (fifo ? 0xc0 : 0));
    }

    private byte ReadLineStatus()
    {
        byte errors = ReceiveErrors;
        byte status = errors;
        if (overrun)
            status |= OverrunError;
        if (receive.Count > 0)
            status |= DataReady;
        if (transmit.Count == 0)
            status |= HoldingEmpty;
        if (transmit.Count == 0 && transmitCompleteAt is null)
            status |= TransmitterEmpty;
        if (fifo && (errors != 0 || receive.Skip(1).Any(frame => frame.Errors != 0)))
            status |= FifoError;

        overrun = false;
        receiveHeadErrorsRead = true;
        return status;
    }

    private void WriteFifoControl(byte value)
    {
        bool enabled = (value & 1) != 0;
        bool discardBothFifos = enabled != fifo;
        fifo = enabled;
        receiveTrigger = fifo ? (value >> 6) switch { 0 => 1, 1 => 4, 2 => 8, _ => 14 } : 1;

        if (discardBothFifos || (fifo && (value & 2) != 0))
        {
            receive.Clear();
            receiveHeadErrorsRead = false;
            overrun = false;
        }

        if (discardBothFifos || (fifo && (value & 4) != 0))
        {
            transmit.Clear();
            queuedTransmitPair = false;
            transmitInterruptAt = null;
            transmitterPending = true;
        }
        RestartReceiveTimeout();
    }

    private byte ModemLines
    {
        get
        {
            if (!Loopback)
                return 0xb0; // CTS, DSR and DCD asserted on the virtual serial link.
            int lines = (modemControl & 0x0c) << 4;
            lines |= (modemControl & 2) << 3; // RTS -> CTS
            lines |= (modemControl & 1) << 5; // DTR -> DSR
            return (byte)lines;
        }
    }

    private void WriteModemControl(byte value)
    {
        byte oldLines = ModemLines;
        modemControl = (byte)(value & 0x1f);
        byte newLines = ModemLines;
        modemDelta |= (byte)(((oldLines ^ newLines) & 0xb0) >> 4);
        if ((oldLines & 0x40) != 0 && (newLines & 0x40) == 0)
            modemDelta |= 4; // Ring indicator reports only a trailing edge.
    }

    private byte ReadModemStatus()
    {
        byte status = (byte)(ModemLines | modemDelta);
        modemDelta = 0;
        return status;
    }
}
