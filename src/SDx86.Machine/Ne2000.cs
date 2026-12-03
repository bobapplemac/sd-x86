using System.Diagnostics.CodeAnalysis;

namespace SDx86.Machine;

/// <summary>NE2000 ISA register and packet RAM interface backed by complete Ethernet frames.</summary>
internal sealed class Ne2000
{
    public const ushort BasePort = 0x300;
    public const int InterruptRequest = 5;
    private const int RamStart = 0x4000;
    private const int RamEnd = 0x8000;
    private const int MinimumFrameBytes = 60;
    private const int MaximumFrameBytes = 1518;
    private const int OutputQueueLimit = 16;

    private const byte Stop = 0x01;
    private const byte Start = 0x02;
    private const byte Transmit = 0x04;
    private const byte RemoteRead = 0x08;
    private const byte RemoteWrite = 0x10;
    private const byte AbortDma = 0x20;
    private const byte DmaCommand = 0x38;

    private const byte Received = 0x01;
    private const byte Transmitted = 0x02;
    private const byte TransmitError = 0x08;
    private const byte RingOverrun = 0x10;
    private const byte CounterOverflow = 0x20;
    private const byte RemoteComplete = 0x40;
    private const byte ResetStatus = 0x80;

    private readonly byte[] packetRam = new byte[RamEnd - RamStart];
    private readonly byte[] stationProm = new byte[32];
    private readonly byte[] physicalAddress = new byte[6];
    private readonly byte[] multicastMask = new byte[8];
    private readonly byte[] counters = new byte[3];
    private readonly Queue<byte[]> outgoing = new();
    private readonly Action<bool> interruptLine;
    private byte command;
    private bool running;
    private bool interruptAsserted;
    private byte interruptStatus;
    private byte interruptMask;
    private byte receiveConfiguration;
    private byte receiveStatus;
    private byte transmitConfiguration;
    private byte transmitStatus;
    private byte dataConfiguration;
    private byte startPage;
    private byte stopPage;
    private byte boundaryPage;
    private byte currentPage;
    private byte transmitPage;
    private ushort transmitCount;
    private ushort remoteAddress;
    private ushort remoteCount;

    public Ne2000(Action<bool> interruptLine, ReadOnlySpan<byte> address)
    {
        this.interruptLine = interruptLine;
        if (address.IsEmpty)
            address = [0x02, 0x53, 0x44, 0x58, 0x38, 0x36]; // Historical fixture address.
        if (address.Length != 6 || (address[0] & 3) != 2)
            throw new ArgumentException("The station address must be a locally administered unicast MAC address.", nameof(address));
        for (int index = 0; index < address.Length; index++)
            stationProm[index * 2] = stationProm[index * 2 + 1] = address[index];
        stationProm.AsSpan(28).Fill(0x57);
        Reset();
    }

    // A driver can write PSTART - 1 as the predecessor of the first page after wrapping.
    private bool ValidRing => startPage >= RamStart >> 8 && stopPage <= RamEnd >> 8 && stopPage > startPage &&
                              currentPage >= startPage && currentPage < stopPage &&
                              boundaryPage >= startPage - 1 && boundaryPage < stopPage;

    public uint Read(int register, int bytes)
    {
        if (register == 0x10)
            return ReadDmaData(bytes);
        if (bytes != 1)
            return bytes == 2 ? ushort.MaxValue : uint.MaxValue;
        if (register == 0x1f)
        {
            Reset();
            return 0;
        }
        if (register == 0)
            return command;
        if (register >= 0x10)
            return byte.MaxValue;

        return (command >> 6) switch
        {
            0 => ReadPageZero(register),
            1 => register switch
            {
                <= 6 => physicalAddress[register - 1],
                7 => currentPage,
                _ => multicastMask[register - 8],
            },
            2 => register switch
            {
                1 => startPage,
                2 => stopPage,
                3 => boundaryPage,
                4 => transmitPage,
                12 => receiveConfiguration,
                13 => transmitConfiguration,
                14 => dataConfiguration,
                15 => interruptMask,
                _ => (byte)0,
            },
            _ => byte.MaxValue,
        };
    }

    public void Write(int register, int bytes, uint value)
    {
        if (register == 0x10)
        {
            WriteDmaData(bytes, value);
            return;
        }
        if (bytes != 1 || register >= 0x10)
            return;

        byte data = (byte)value;
        if (register == 0)
        {
            WriteCommand(data);
            return;
        }
        switch (command >> 6)
        {
            case 0:
                WritePageZero(register, data);
                break;
            case 1:
                if (register <= 6)
                    physicalAddress[register - 1] = data;
                else if (register == 7)
                    currentPage = data;
                else
                    multicastMask[register - 8] = data;
                break;
        }
    }

    private byte ReadPageZero(int register) => register switch
    {
        1 => 0, // No independently running local DMA between frame transactions.
        2 => currentPage,
        3 => boundaryPage,
        4 => transmitStatus,
        5 or 6 => 0,
        7 => interruptStatus,
        8 => (byte)remoteAddress,
        9 => (byte)(remoteAddress >> 8),
        10 or 11 => 0,
        12 => receiveStatus,
        _ => ReadCounter(register - 13),
    };

    private void WritePageZero(int register, byte value)
    {
        switch (register)
        {
            case 1: startPage = value; break;
            case 2: stopPage = value; break;
            case 3: boundaryPage = value; break;
            case 4: transmitPage = value; break;
            case 5: transmitCount = (ushort)((transmitCount & 0xff00) | value); break;
            case 6: transmitCount = (ushort)((transmitCount & 0x00ff) | (value << 8)); break;
            case 7:
                interruptStatus &= (byte)~(value & 0x7f);
                UpdateInterruptLine();
                break;
            case 8: remoteAddress = (ushort)((remoteAddress & 0xff00) | value); break;
            case 9: remoteAddress = (ushort)((remoteAddress & 0x00ff) | (value << 8)); break;
            case 10: remoteCount = (ushort)((remoteCount & 0xff00) | value); break;
            case 11: remoteCount = (ushort)((remoteCount & 0x00ff) | (value << 8)); break;
            case 12: receiveConfiguration = (byte)(value & 0x3f); break;
            case 13: transmitConfiguration = (byte)(value & 0x1f); break;
            case 14: dataConfiguration = (byte)(value & 0x7f); break;
            case 15:
                interruptMask = (byte)(value & 0x7f);
                UpdateInterruptLine();
                break;
        }
    }

    private void WriteCommand(byte value)
    {
        command = (byte)(value & ~Transmit);
        if ((value & Stop) != 0)
        {
            running = false;
            interruptStatus |= ResetStatus;
        }
        else if ((value & Start) != 0)
        {
            running = true;
            interruptStatus &= unchecked((byte)~ResetStatus);
        }
        if (running && remoteCount == 0 && (value & DmaCommand) == RemoteRead)
            Raise(RemoteComplete);
        if ((value & Transmit) != 0)
            TransmitFrame();
    }

    private uint ReadDmaData(int bytes)
    {
        uint value = 0;
        for (int index = 0; index < bytes; index++)
        {
            byte data = 0xff;
            if ((command & DmaCommand) == RemoteRead && remoteCount != 0)
            {
                if (remoteAddress < stationProm.Length)
                    data = stationProm[remoteAddress];
                else if (remoteAddress is >= RamStart and < RamEnd)
                    data = packetRam[remoteAddress - RamStart];
                AdvanceDma();
            }
            value |= (uint)data << (index * 8);
        }
        return value;
    }

    private void WriteDmaData(int bytes, uint value)
    {
        if ((command & DmaCommand) != RemoteWrite)
            return;
        for (int index = 0; index < bytes && remoteCount != 0; index++)
        {
            if (remoteAddress is >= RamStart and < RamEnd)
                packetRam[remoteAddress - RamStart] = (byte)(value >> (index * 8));
            AdvanceDma();
        }
    }

    private void AdvanceDma()
    {
        remoteAddress++;
        if (startPage >= RamStart >> 8 && stopPage <= RamEnd >> 8 &&
            stopPage > startPage && remoteAddress == stopPage << 8)
            remoteAddress = (ushort)(startPage << 8);
        remoteCount--;
        if (remoteCount == 0)
            Raise(RemoteComplete);
    }

    private void TransmitFrame()
    {
        int address = transmitPage << 8;
        int loopback = (transmitConfiguration >> 1) & 3;
        if (!running || transmitCount is < 14 or > MaximumFrameBytes ||
            address < RamStart || address + transmitCount > RamEnd || loopback > 1 ||
            (loopback == 0 && outgoing.Count >= OutputQueueLimit))
        {
            transmitStatus = 0x08; // Aborted transmit.
            Raise(TransmitError);
            return;
        }

        byte[] frame = new byte[Math.Max((int)transmitCount, MinimumFrameBytes)];
        packetRam.AsSpan(address - RamStart, transmitCount).CopyTo(frame);
        if (loopback == 1)
            Receive(frame);
        else
            outgoing.Enqueue(frame);
        transmitStatus = 1;
        Raise(Transmitted);
    }

    public bool TryReadFrame([NotNullWhen(true)] out byte[]? frame) => outgoing.TryDequeue(out frame);

    public void Receive(ReadOnlySpan<byte> frame)
    {
        if (!running || !ValidRing || (receiveConfiguration & 0x20) != 0 ||
            frame.Length is < 14 or > MaximumFrameBytes || !AcceptAddress(frame[..6]))
            return;

        int packetLength = Math.Max(frame.Length, MinimumFrameBytes);
        int pages = (packetLength + 8 + 255) >> 8; // Four-byte ring header and four-byte FCS.
        int available = boundaryPage - currentPage;
        if (available < 0)
            available += stopPage - startPage;
        if (pages >= available)
        {
            receiveStatus = 0x10; // Missed packet.
            counters[2]++;
            Raise(counters[2] == 0x80 ? (byte)(RingOverrun | CounterOverflow) : RingOverrun);
            return;
        }

        int next = currentPage + pages;
        if (next >= stopPage)
            next -= stopPage - startPage;
        int address = currentPage << 8;
        receiveStatus = (byte)(1 | ((frame[0] & 1) != 0 ? 0x20 : 0));
        WriteRing(ref address, receiveStatus);
        WriteRing(ref address, (byte)next);
        WriteRing(ref address, (byte)(packetLength + 4));
        WriteRing(ref address, (byte)((packetLength + 4) >> 8));
        uint crc = uint.MaxValue;
        for (int index = 0; index < packetLength; index++)
        {
            byte data = index < frame.Length ? frame[index] : (byte)0;
            WriteRing(ref address, data);
            crc = AppendCrc(crc, data);
        }
        crc = ~crc;
        for (int index = 0; index < 4; index++)
            WriteRing(ref address, (byte)(crc >> (index * 8)));
        currentPage = (byte)next;
        Raise(Received);
    }

    private void WriteRing(ref int address, byte value)
    {
        packetRam[address - RamStart] = value;
        address++;
        if (address == stopPage << 8)
            address = startPage << 8;
    }

    private bool AcceptAddress(ReadOnlySpan<byte> address)
    {
        if ((receiveConfiguration & 0x10) != 0)
            return true;
        if ((address[0] & 1) == 0)
            return address.SequenceEqual(physicalAddress);
        if (address.IndexOfAnyExcept((byte)0xff) < 0)
            return (receiveConfiguration & 4) != 0;
        if ((receiveConfiguration & 8) == 0)
            return false;

        uint crc = uint.MaxValue;
        foreach (byte value in address)
            crc = AppendCrc(crc, value);
        int hash = 0;
        for (int bit = 0; bit < 6; bit++)
            hash = (hash << 1) | (int)((crc >> bit) & 1);
        return (multicastMask[hash >> 3] & (1 << (hash & 7))) != 0;
    }

    private static uint AppendCrc(uint crc, byte value)
    {
        crc ^= value;
        for (int bit = 0; bit < 8; bit++)
            crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb8_8320u : 0);
        return crc;
    }

    private byte ReadCounter(int index)
    {
        byte value = counters[index];
        counters[index] = 0;
        return value;
    }

    private void Reset()
    {
        command = Stop | AbortDma;
        running = false;
        interruptStatus = ResetStatus;
        interruptMask = 0;
        receiveConfiguration = transmitConfiguration = dataConfiguration = 0;
        receiveStatus = transmitStatus = 0;
        startPage = stopPage = currentPage = boundaryPage = transmitPage = 0;
        transmitCount = remoteAddress = remoteCount = 0;
        for (int index = 0; index < physicalAddress.Length; index++)
            physicalAddress[index] = stationProm[index * 2];
        Array.Clear(multicastMask);
        Array.Clear(counters);
        outgoing.Clear();
        UpdateInterruptLine();
    }

    private void Raise(byte status)
    {
        interruptStatus |= status;
        UpdateInterruptLine();
    }

    private void UpdateInterruptLine()
    {
        bool asserted = (interruptStatus & interruptMask) != 0;
        if (asserted != interruptAsserted)
        {
            interruptAsserted = asserted;
            interruptLine(asserted);
        }
    }
}
