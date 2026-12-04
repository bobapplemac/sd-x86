using SDx86.Machine;

internal static class UartChecks
{
    public static void DivisorAndTransmitTiming()
    {
        var uart = ConfiguredUart();
        uart.Write(1, 2);
        Require(uart.Read(2) == 2 && uart.Read(2) == 1, "Reading IIR must clear the pending THRE interrupt.");
        uart.Write(0, (byte)'A');
        Require(uart.Read(5) == 0x20 && uart.NextEvent == 104, "THR can be empty while the shift register is busy.");
        uart.Write(0, (byte)'B');
        Require(uart.Read(5) == 0 && uart.Read(2) == 1, "A queued second character must clear THRE and TEMT.");
        uart.AdvanceTo(103);
        Require(!uart.TryReadOutput(out _), "A frame must not finish before its stop bit.");
        uart.AdvanceTo(104);
        Require(uart.TryReadOutput(out byte first) && first == 'A' && uart.NextEvent == 208,
            "The first frame must finish at the configured rate before shifting the second.");
        Require(uart.Read(5) == 0x20 && uart.Read(2) == 2,
            "Draining THR into the shift register must interrupt without setting TEMT.");
        uart.AdvanceTo(208);
        Require(uart.TryReadOutput(out byte second) && second == 'B' && uart.Read(5) == 0x60,
            "Only the last frame completing can set TEMT.");
    }

    public static void FifoTransmitInterruptTiming()
    {
        var ports = new AtPortBus(new BoardMemory(2));
        ports.Write(0x21, 1, 0xef);
        ports.Write(0x3fb, 1, 0x83);
        ports.Write(0x3f8, 1, 1);
        ports.Write(0x3fb, 1, 3); // 115200 baud, 8N1.
        ports.Write(0x3fc, 1, 8); // OUT2 routes the UART output to IRQ4.
        ports.Write(0x3fa, 1, 1);
        ports.Write(0x3f9, 1, 2);
        AcknowledgeTransmitInterrupt(); // Enabling FIFO mode has an immediate initial notification.

        ports.Write(0x3f8, 1, (byte)'A');
        Require(ports.NextEvent == 94 && ports.Read(0x3fa, 1) == 0xc1 &&
            ports.Read(0x3fd, 1) == 0x20 && !ports.Pic.InterruptPending,
            "An empty FIFO can report THRE while the transmit interrupt is still delayed.");
        ports.AdvanceTo(93);
        Require(!ports.Pic.InterruptPending, "IRQ4 must wait through the start and data bits.");
        ports.AdvanceTo(94);
        AcknowledgeTransmitInterrupt();
        Require(ports.Read(0x3fd, 1) == 0x20 && !ports.TryReadSerialOutput(out _),
            "The transmit interrupt precedes completion of the character.");

        ports.Write(0x3f8, 1, (byte)'B');
        ports.Write(0x3f8, 1, (byte)'C');
        ports.AdvanceTo(208);
        AcknowledgeTransmitInterrupt(); // Two bytes queued together suppress the delay.
        Require(ports.NextEvent == 312 && ports.Read(0x3fd, 1) == 0x20,
            "The last queued character still has to finish shifting.");
        ports.AdvanceTo(312);
        Require(ports.Read(0x3fd, 1) == 0x60, "TEMT only asserts after the last stop bit.");

        ports.Write(0x3f8, 1, (byte)'D');
        ports.Write(0x3f9, 1, 0);
        ports.Write(0x3f9, 1, 2);
        Require(!ports.Pic.InterruptPending, "Toggling IER must not bypass a scheduled delay.");
        ports.Write(0x3fa, 1, 0);
        Require(ports.Pic.InterruptPending && ports.Pic.Acknowledge() == 0x0c && ports.Read(0x3fa, 1) == 2,
            "Changing FIFO mode resets the delay and reports empty immediately.");

        var uart = ConfiguredUart();
        uart.Write(2, 1);
        uart.Write(1, 2);
        Require(uart.Read(2) == 0xc2, "The FIFO enable interrupt must be pending.");
        uart.Write(0, (byte)'A');
        uart.Write(0, (byte)'B');
        uart.AdvanceTo(94);
        Require(uart.Read(2) == 0xc1 && uart.NextEvent == 104, "Refilling the FIFO cancels its old empty deadline.");
        uart.AdvanceTo(104);
        Require(uart.Read(2) == 0xc1 && uart.NextEvent == 198, "A single queued byte starts a fresh delay.");
        uart.AdvanceTo(198);
        Require(uart.Read(2) == 0xc2, "The second empty deadline must notify the guest.");

        void AcknowledgeTransmitInterrupt()
        {
            Require(ports.Pic.InterruptPending && ports.Pic.Acknowledge() == 0x0c &&
                ports.Read(0x3fa, 1) == 0xc2, "A transmit-empty notification must reach IRQ4 and IIR.");
            ports.Write(0x20, 1, 0x20);
        }
    }

    public static void ReceiveFifoAndTimeout()
    {
        var uart = ConfiguredUart();
        uart.Write(2, 0x41); // FIFO enabled, receive trigger 4.
        uart.Write(1, 0x05);
        uart.ReceiveByte(0x11);
        uart.ReceiveByte(0x22, 0x04); // Parity error on the second frame.
        uart.ReceiveByte(0x33);
        Require(uart.Read(2) == 0xc1 && uart.NextEvent == 416, "Three frames must wait below the receive trigger.");
        uart.AdvanceTo(415);
        Require(uart.Read(2) == 0xc1, "The FIFO timeout must wait four character times.");
        uart.AdvanceTo(416);
        Require(uart.Read(2) == 0xcc && uart.Read(0) == 0x11, "Reading the FIFO must acknowledge its timeout.");
        Require(uart.Read(2) == 0xc6 && uart.Read(5) == 0xe5,
            "The next frame's parity error must be reported as a higher-priority line interrupt.");
        Require(uart.Read(2) == 0xc1 && uart.Read(0) == 0x22 && uart.Read(0) == 0x33,
            "Reading LSR must clear line status without dropping data.");

        for (byte value = 0; value < 17; value++)
            uart.ReceiveByte(value);
        Require(uart.Read(2) == 0xc6 && (uart.Read(5) & 2) != 0, "The seventeenth frame must report FIFO overrun.");
        Require(uart.Read(2) == 0xc4, "The full FIFO must keep the receive interrupt after line status clears.");
        for (byte value = 0; value < 16; value++)
            Require(uart.Read(0) == value, "Overrun must preserve the earlier FIFO frames.");
        Require(uart.Read(2) == 0xc1, "Emptying the FIFO must clear receive interrupts.");
    }

    public static void SerialLoopbackAndIrqRouting()
    {
        var uart = ConfiguredUart();
        uart.Write(4, 0x1f);
        Require(uart.Read(6) == 0xf0, "Loopback must route the modem outputs into the corresponding inputs.");
        uart.Write(4, 0x1b);
        Require(uart.Read(6) == 0xb4 && uart.Read(6) == 0xb0, "MSR must report and clear the RI falling edge.");
        uart.Write(0, 0x5a);
        uart.AdvanceTo(104);
        Require(uart.Read(0) == 0x5a && !uart.TryReadOutput(out _), "Loopback data must reach RBR without host output.");

        var ports = new AtPortBus(new BoardMemory(2));
        ports.Write(0x21, 1, 0xef); // Enable master IRQ4.
        ports.Write(0x3fb, 1, 3);
        ports.Write(0x3f9, 1, 1);
        ports.ReceiveSerialByte(0x61);
        Require(!ports.Pic.InterruptPending, "COM1 INT must remain gated when OUT2 is clear.");
        ports.Write(0x3fc, 1, 8);
        Require(ports.Pic.InterruptPending && ports.Pic.Acknowledge() == 0x0c, "COM1 OUT2 must route the USART interrupt to IRQ4.");
        Require(ports.Read(0x3f8, 1) == 0x61, "The guest must receive input through the COM1 register.");
        ports.Write(0x20, 1, 0x20);
        Require(!ports.Pic.InterruptPending, "Draining RBR and issuing EOI must remove the interrupt.");
    }

    public static void ReceiveTimeoutRoutesThroughIrq4()
    {
        var machine = new AtMachine(ramMiB: 2, realtime: true);
        AtPortBus ports = machine.Ports;
        ports.Write(0x21, 1, 0xef); // Unmask master IRQ4.
        ports.Write(0x3fb, 1, 0x83);
        ports.Write(0x3f8, 1, 1);
        ports.Write(0x3f9, 1, 0);
        ports.Write(0x3fb, 1, 3); // 115200 baud, 8N1.
        ports.Write(0x3fa, 1, 0xc1); // FIFO enabled, receive trigger 14.
        ports.Write(0x3fc, 1, 8); // OUT2 routes COM1 to the PIC.
        ports.Write(0x3f9, 1, 5); // Enable receive and line status interrupts.

        ulong tick = 1000;
        foreach (byte value in "root\r"u8)
        {
            tick += 40;
            machine.SynchronizeClock(tick * AtMachine.TimeStampTicksPerClock);
            ports.ReceiveSerialByte(value);
            Require(!ports.Pic.InterruptPending, "Input below the trigger must wait for the FIFO timeout.");
        }

        const ulong receiveTimeout = 416; // Four 104-tick characters at this divisor.
        Require(ports.NextWakeEvent == tick + receiveTimeout, "The board must expose the UART timeout as a wake deadline.");
        machine.SynchronizeClock((tick + receiveTimeout - 1) * AtMachine.TimeStampTicksPerClock);
        Require(!ports.Pic.InterruptPending, "Another character must restart the receive timeout.");
        machine.SynchronizeClock((tick + receiveTimeout) * AtMachine.TimeStampTicksPerClock);
        Require(ports.Pic.InterruptPending && ports.Pic.Acknowledge() == 0x0c,
            "The receive timeout must reach the master PIC as IRQ4.");
        Require(ports.Read(0x3fa, 1) == 0xcc, "IIR must report a FIFO timeout.");
        foreach (byte expected in "root\r"u8)
            Require(ports.Read(0x3f8, 1) == expected, "RBR must return the input in order.");
        ports.Write(0x20, 1, 0x20);
        Require(!ports.Pic.InterruptPending, "Draining the receive FIFO and issuing EOI must clear IRQ4.");
    }

    private static Uart16550A ConfiguredUart()
    {
        var uart = new Uart16550A();
        uart.Write(3, 0x83);
        uart.Write(0, 1);
        uart.Write(1, 0);
        Require(uart.Read(0) == 1 && uart.Read(1) == 0, "DLAB must bank the divisor registers.");
        uart.Write(3, 3); // 115200 baud, 8 data bits, no parity, one stop bit.
        return uart;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
