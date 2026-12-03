using SDx86.Machine;

internal static class Ne2000Checks
{
    private const ushort Base = 0x300;
    private const ushort Data = Base + 0x10;

    public static void ConfiguredStationAddressSurvivesReset()
    {
        byte[] firstAddress = [0x02, 0x12, 0x34, 0x56, 0x78, 0x9a];
        byte[] secondAddress = [0x06, 0x12, 0x34, 0x56, 0x78, 0x9b];
        AtPortBus first = new AtMachine(2, enableEthernet: true, ethernetAddress: firstAddress).Ports;
        AtPortBus second = new AtMachine(2, enableEthernet: true, ethernetAddress: secondAddress).Ports;

        first.Write(Base, 1, 0x61); // Stop, page 1.
        first.Write(Base + 1, 1, 0x10); // Driver-programmable address is separate from the PROM.
        Equal(0x10, first.Read(Base + 1, 1));
        VerifyStationAddress(first, firstAddress);
        VerifyStationAddress(second, secondAddress);

        SetRing(first, first: 0x46, limit: 0x4a, boundary: 0x46, cursor: 0x47);
        SetRing(second, first: 0x46, limit: 0x4a, boundary: 0x46, cursor: 0x47);
        byte[] frame = new byte[60];
        firstAddress.CopyTo(frame, 0);
        second.ReceiveEthernetFrame(frame);
        first.ReceiveEthernetFrame(frame);
        Equal(1, first.Read(Base + 7, 1) & 1);
        Equal(0, second.Read(Base + 7, 1) & 1);

        first.Write(Base + 7, 1, 1); // Acknowledge the first NIC's receive status.
        secondAddress.CopyTo(frame, 0);
        first.ReceiveEthernetFrame(frame);
        second.ReceiveEthernetFrame(frame);
        Equal(0, first.Read(Base + 7, 1) & 1);
        Equal(1, second.Read(Base + 7, 1) & 1);
    }

    private static void VerifyStationAddress(AtPortBus ports, byte[] address)
    {
        ports.Read(Base + 0x1f, 1);
        ports.Write(Base, 1, 0x61);
        for (int index = 0; index < address.Length; index++)
            Equal(address[index], ports.Read((ushort)(Base + 1 + index), 1));
        BeginDma(ports, 0, 12, read: true);
        foreach (byte value in address)
            Equal((uint)(value | value << 8), ports.Read(Data, 2));
    }

    public static void StationPromAndRemoteDma()
    {
        Equal(0xff, new AtPortBus(new BoardMemory(2)).Read(Base, 1));
        AtPortBus ports = CreateBoard();
        ports.Read(Base + 0x1f, 1);
        ports.Write(Base + 0x1f, 1, 0);
        Equal(0x80, ports.Read(Base + 7, 1));
        ports.Write(Base + 15, 1, 0x40);
        BeginDma(ports, 0, 32, read: true);
        ushort[] prom =
        [
            0x0202, 0x5353, 0x4444, 0x5858, 0x3838, 0x3636, 0, 0,
            0, 0, 0, 0, 0, 0, 0x5757, 0x5757
        ];
        foreach (ushort word in prom)
            Equal(word, ports.Read(Data, 2));
        Equal(0x40, ports.Read(Base + 7, 1));
        Equal(32, ports.Read(Base + 8, 1));
        CompleteInterrupt(ports, 0x40);

        BeginDma(ports, 0x4000, 5, read: false);
        ports.Write(Data, 4, 0x67452301);
        ports.Write(Data, 1, 0x89);
        CompleteInterrupt(ports, 0x40);
        BeginDma(ports, 0x4000, 5, read: true);
        Equal(0x67452301, ports.Read(Data, 4));
        Equal(0xff89, ports.Read(Data, 2));
        Equal(5, ports.Read(Base + 8, 1));
        Equal(0x40, ports.Read(Base + 9, 1));
        CompleteInterrupt(ports, 0x40);

        BeginDma(ports, 0x4000, 0, read: true); // Standard IRQ probe.
        CompleteInterrupt(ports, 0x40);
    }

    public static void RingWrapFilteringAndOverrun()
    {
        AtPortBus ports = CreateBoard();
        SetRing(ports, first: 0x46, limit: 0x4a, boundary: 0x48, cursor: 0x49);
        ports.Write(Base + 12, 1, 4); // Broadcast enabled.
        ports.Write(Base + 15, 1, 0x11);
        var frame = new byte[300];
        for (int index = 0; index < frame.Length; index++)
            frame[index] = (byte)index;
        ports.ReceiveEthernetFrame(frame); // Unrelated unicast.
        Equal(0, ports.Read(Base + 7, 1));

        frame.AsSpan(0, 6).Fill(0xff);
        ports.ReceiveEthernetFrame(frame);
        Equal(0x21, ports.Read(Base + 12, 1));
        CompleteInterrupt(ports, 1);
        ports.Write(Base, 1, 0x62);
        Equal(0x47, ports.Read(Base + 7, 1));
        BeginDma(ports, 0x4900, 308, read: true);
        Equal(0x01304721, ports.Read(Data, 4));
        foreach (byte value in frame)
            Equal(value, ports.Read(Data, 1));
        Equal(0x6084e22a, ports.Read(Data, 4)); // Ethernet CRC-32 of the test frame.

        ports.ReceiveEthernetFrame(frame);
        Equal(0x10, ports.Read(Base + 12, 1));
        CompleteInterrupt(ports, 0x10);
        Equal(1, ports.Read(Base + 15, 1)); // Missed-packet counter is read-to-clear.
        Equal(0, ports.Read(Base + 15, 1));
    }

    public static void TransmitAndInternalLoopback()
    {
        AtPortBus ports = CreateBoard();
        SetRing(ports, first: 0x46, limit: 0x50, boundary: 0x46, cursor: 0x47);
        ports.Write(Base + 12, 1, 0x10); // Promiscuous for this loopback.
        ports.Write(Base + 15, 1, 0x0b);
        BeginDma(ports, 0x4000, 60, read: false);
        var frame = new byte[60];
        for (int index = 0; index < frame.Length; index++)
        {
            frame[index] = (byte)(index + 2);
            ports.Write(Data, 1, frame[index]);
        }
        ports.Write(Base + 4, 1, 0x40);
        ports.Write(Base + 5, 1, 60);
        ports.Write(Base, 1, 0x26);
        Equal(1, ports.Read(Base + 4, 1));
        if (!ports.TryReadEthernetFrame(out byte[]? transmitted) || !transmitted.AsSpan().SequenceEqual(frame))
            throw new InvalidOperationException("The NIC must provide the complete transmitted Ethernet frame.");
        CompleteInterrupt(ports, 2);

        ports.Write(Base + 13, 1, 2);
        ports.Write(Base, 1, 0x26);
        Equal(3, ports.Read(Base + 7, 1) & 3);
        if (ports.TryReadEthernetFrame(out _))
            throw new InvalidOperationException("Internal loopback placed a frame on the host link.");
        CompleteInterrupt(ports, 3);

        ports.Write(Base + 4, 1, 0x7f);
        ports.Write(Base + 5, 1, 0);
        ports.Write(Base + 6, 1, 2);
        ports.Write(Base, 1, 0x26);
        Equal(8, ports.Read(Base + 4, 1));
        CompleteInterrupt(ports, 8);
    }

    public static void ReceivesAfterBoundaryWrap()
    {
        AtPortBus ports = CreateBoard();
        SetRing(ports, first: 0x46, limit: 0x4a, boundary: 0x48, cursor: 0x49);
        ports.Write(Base + 12, 1, 4);
        ports.Write(Base + 15, 1, 1);
        var frame = new byte[60];
        frame.AsSpan(0, 6).Fill(0xff);
        ports.ReceiveEthernetFrame(frame);
        CompleteInterrupt(ports, 1);

        ports.Write(Base, 1, 0x62);
        Equal(0x46, ports.Read(Base + 7, 1));
        ports.Write(Base, 1, 0x22);
        ports.Write(Base + 3, 1, 0x45); // The driver sets BNRY to the next unread page minus one.
        ports.ReceiveEthernetFrame(frame);
        CompleteInterrupt(ports, 1);
        Equal(0x45, ports.Read(Base + 3, 1));

        ports.Write(Base, 1, 0x62);
        Equal(0x47, ports.Read(Base + 7, 1));
        BeginDma(ports, 0x4600, 4, read: true);
        Equal(0x00404721, ports.Read(Data, 4));
    }

    private static AtPortBus CreateBoard()
    {
        var ports = new AtPortBus(new BoardMemory(2), enableEthernet: true);
        ports.Write(0x21, 1, 0xdf); // Unmask IRQ5 on the master PIC.
        return ports;
    }

    private static void SetRing(AtPortBus ports, byte first, byte limit, byte boundary, byte cursor)
    {
        ports.Write(Base, 1, 0x21);
        ports.Write(Base + 1, 1, first);
        ports.Write(Base + 2, 1, limit);
        ports.Write(Base + 3, 1, boundary);
        ports.Write(Base, 1, 0x61);
        ports.Write(Base + 7, 1, cursor);
        ports.Write(Base, 1, 0x22);
    }

    private static void BeginDma(AtPortBus ports, ushort address, ushort length, bool read)
    {
        ports.Write(Base, 1, 0x22);
        ports.Write(Base + 8, 1, (byte)address);
        ports.Write(Base + 9, 1, (byte)(address >> 8));
        ports.Write(Base + 10, 1, (byte)length);
        ports.Write(Base + 11, 1, (byte)(length >> 8));
        ports.Write(Base, 1, read ? 0x0aU : 0x12U);
    }

    private static void CompleteInterrupt(AtPortBus ports, byte cause)
    {
        Equal(cause, ports.Read(Base + 7, 1) & cause);
        Equal(0x0d, ports.Pic.Acknowledge());
        ports.Write(Base + 7, 1, cause);
        ports.Write(0x20, 1, 0x20);
    }

    private static void Equal(uint expected, uint actual)
    {
        if (actual != expected)
            throw new InvalidOperationException($"Expected NE2000 value {expected:X}, observed {actual:X}.");
    }
}
