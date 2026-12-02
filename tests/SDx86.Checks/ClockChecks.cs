using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using SDx86.Machine;

internal static class ClockChecks
{
    public static void CompareRealtimeScale(string cli)
    {
        Type clock = Assembly.LoadFrom(Path.GetFullPath(cli)).GetType("RealtimeClock", throwOnError: true)!;
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var scale = clock.GetMethod("ScaleElapsed", flags)!.CreateDelegate<Func<ulong, ulong>>();
        ulong overflow = (ulong)clock.GetField("MaxSingleWordElapsed", flags)!.GetValue(null)!;
        ulong frequency = (ulong)Stopwatch.Frequency;
        ulong[] samples =
        [
            0, 1, frequency - 1, frequency, frequency + 1,
            overflow - 1, overflow, overflow + 1, overflow + 2, long.MaxValue, ulong.MaxValue,
        ];
        foreach (ulong elapsed in samples)
        {
            BigInteger expected = (BigInteger)elapsed * AtMachine.TimeStampRate / frequency;
            Require(scale(elapsed) == (ulong)(expected & ulong.MaxValue),
                $"Host ticks {elapsed} must scale exactly at stopwatch frequency {frequency}.");
        }
        Console.WriteLine($"PASS exact elapsed TSC conversion across the wide-product boundary at {frequency} Hz");
    }

    public static void PitRateGeneratorCountLatchAndReadBack()
    {
        var changes = new List<bool>();
        var pit = new Pit8254(changes.Add);
        pit.Write(3, 0x34); // Channel 0, low/high bytes, mode 2.
        pit.Write(0, 5);
        pit.Write(0, 0);
        pit.Write(3, 0xe2); // Latch channel 0 status before the load clock.
        Require(pit.Read(0) == 0xf4 && pit.NextEvent == 1, "The programmed count must be null until the next clock.");
        pit.AdvanceTo(3);
        pit.Write(3, 0); // Save a count of 3.
        pit.AdvanceTo(5);
        Require(changes.SequenceEqual(new[] { true, false }), "Mode 2 must drive one low clock at count 1.");
        Require(pit.Read(0) == 3 && pit.Read(0) == 0, "The latched count must survive a later counter transition.");
        pit.Write(3, 0xe2);
        Require(pit.Read(0) == 0x34, "Read-back status must show OUT low and a loaded count.");
        pit.AdvanceTo(6);
        Require(changes.SequenceEqual(new[] { true, false, true }) && pit.NextEvent == 10,
            "The rate generator must reload after its one-clock pulse.");
    }

    public static void PitOddSquareWaveAndBcdTerminalCount()
    {
        var pit = new Pit8254(_ => { });
        pit.Write(3, 0xb6); // Channel 2, mode 3, gate initially low.
        pit.Write(2, 5);
        pit.Write(2, 0);
        Require(pit.SpeakerOutput && pit.NextEvent is null, "A disabled square-wave counter must keep OUT high.");
        pit.SetSpeakerGate(true);
        pit.AdvanceTo(3);
        Require(pit.SpeakerOutput, "The odd count's high phase should occupy three clocks.");
        pit.AdvanceTo(4);
        Require(!pit.SpeakerOutput, "The odd count's low phase should start at clock four.");
        pit.AdvanceTo(6);
        Require(pit.SpeakerOutput, "The low phase should last two clocks.");
        pit.SetSpeakerGate(false);

        pit.Write(3, 0x31); // Channel 0, mode 0, BCD.
        pit.Write(0, 0x12);
        pit.Write(0, 0);
        pit.AdvanceTo(7);
        pit.Write(3, 0);
        Require(pit.Read(0) == 0x12 && pit.Read(0) == 0, "BCD count read-back must preserve decimal encoding.");
        Require(pit.NextEvent == 19, "A BCD count of 12 must schedule twelve clocks after loading.");
        pit.AdvanceTo(19);
        pit.Write(3, 0xe2);
        Require(pit.Read(0) == 0xb1, "Terminal count must drive OUT high in mode 0.");
    }

    public static void RtcPeriodicCalendarAlarmAndSetMode()
    {
        var transitions = new List<bool>();
        var rtc = new Rtc146818(transitions.Add, new DateTime(2024, 2, 28, 23, 59, 59, DateTimeKind.Utc));
        rtc.Write(0x0b, 0x42);
        Require(rtc.NextEvent == 1166, "The first 1024 Hz periodic event must round up to a board tick.");
        rtc.AdvanceTo(1165);
        Require(transitions.Count == 0, "The periodic IRQ must wait for the oscillator edge.");
        rtc.AdvanceTo(1166);
        Require(rtc.Read(0x0c) == 0xc0 && transitions.SequenceEqual(new[] { true, false }),
            "RTC status C must report and clear the periodic IRQ.");

        rtc.Write(0x0b, 0x22);
        rtc.Write(1, 0xc0);
        rtc.Write(3, 0xc0);
        rtc.Write(5, 0xc0);
        rtc.AdvanceTo(AtMachine.ClockRate - 1);
        Require((rtc.Read(0x0a) & 0x80) != 0, "UIP must assert before the calendar update.");
        rtc.AdvanceTo(AtMachine.ClockRate);
        Require(rtc.Read(0) == 0 && rtc.Read(7) == 0x29 && rtc.Read(8) == 2,
            "The Gregorian calendar must advance across leap-day midnight.");
        Require((rtc.Read(0x0c) & 0xb0) == 0xb0 && rtc.Read(0x0d) == 0x80,
            "The alarm and update flags must latch and VRT must remain valid.");

        rtc.Write(0x0b, 0x84); // SET, binary, 12-hour.
        rtc.Write(4, 0x83); // 3 PM.
        rtc.Write(2, 14);
        rtc.Write(0, 7);
        rtc.AdvanceTo(2 * AtMachine.ClockRate);
        Require(rtc.Read(0) == 7, "SET must freeze the calendar.");
        rtc.Write(0x0b, 0x04);
        rtc.AdvanceTo(3 * AtMachine.ClockRate);
        Require(rtc.Read(0) == 8 && rtc.Read(4) == 0x83, "Clearing SET must resume from the written time.");
        rtc.Write(0x0b, 0x06);
        Require(rtc.Read(4) == 15 && rtc.Read(2) == 14, "Binary 24-hour mode must represent the same calendar time.");
    }

    public static void RtcCalendarWrapPreservesAlarm()
    {
        foreach (bool alarmEnabled in new[] { false, true })
        {
            var transitions = new List<bool>();
            var rtc = new Rtc146818(transitions.Add);
            rtc.Write(0x0a, 0x20); // Disable periodic events.
            rtc.Write(0x0b, 0x82); // SET, BCD, 24-hour time.
            rtc.Write(0x32, 0x99);
            rtc.Write(9, 0x99);
            rtc.Write(8, 0x12);
            rtc.Write(7, 0x31);
            rtc.Write(4, 0x23);
            rtc.Write(2, 0x59);
            rtc.Write(0, 0x59);
            rtc.Write(5, 0);
            rtc.Write(3, 0);
            rtc.Write(1, 0);
            rtc.Write(0x0b, alarmEnabled ? (byte)0x22 : (byte)0x02);

            uint seconds = alarmEnabled ? 4u : 1u;
            rtc.AdvanceTo((ulong)AtMachine.ClockRate * seconds);
            Require(rtc.Read(0x32) == 0 && rtc.Read(9) == 1 &&
                rtc.Read(8) == 1 && rtc.Read(7) == 1 && rtc.Read(0) == seconds - 1,
                "The board calendar must continue from year 0001 after the terminal date.");
            Require(rtc.Read(0x0c) == (alarmEnabled ? 0xb0 : 0x30) &&
                (alarmEnabled ? transitions.SequenceEqual(new[] { true, false }) : transitions.Count == 0),
                "The midnight alarm must latch across rollover and assert IRQ8 only when enabled.");
        }
    }

    public static void HaltFastForwardAndTimestampReplay()
    {
        var first = RunClockRom();
        var second = RunClockRom();
        Require(first.SequenceEqual(second), "Two runs with the same initial state must produce identical boundaries.");
        Require(first.Contains((21UL, 2100UL, 5u, true)) && first.Contains((21UL, 2101UL, 256u, false)),
            "The halted processor must fast-forward to IRQ0 and enter its handler on the next boundary.");
    }

    public static void RealtimeHaltAndGuestTimestampWrite()
    {
        byte[] rom = new byte[65_536];
        new byte[] { 0xea, 0, 0, 0, 0xf0 }.CopyTo(rom, 0xfff0);
        // WRMSR sets IA32_TSC to 0x1234. The handler then samples it with RDTSC.
        new byte[] { 0x66, 0xb9, 0x10, 0, 0, 0, 0x66, 0xb8, 0x34, 0x12, 0, 0,
            0x66, 0x31, 0xd2, 0x0f, 0x30, 0xfb, 0xf4 }.CopyTo(rom, 0);
        new byte[] { 0x0f, 0x31, 0xf4 }.CopyTo(rom, 0x100);
        var machine = new AtMachine(2, rom, realtime: true);
        machine.Memory.LoadRam(8 * 4, [0, 1, 0, 0xf0]);
        machine.Ports.Write(0x21, 1, 0xfe);
        machine.Ports.Write(0x43, 1, 0x30);
        machine.Ports.Write(0x40, 1, 20);
        machine.Ports.Write(0x40, 1, 0);
        machine.SynchronizeClock(500);
        for (int step = 0; step < 7; step++)
            Require(machine.Advance(), "The ROM must reach HLT.");

        Require(machine.Processor.Halted && machine.Tick == 5 && machine.Processor.TimeStampCounter == 0x1234,
            "WRMSR must change the timestamp without driving the board clock.");
        Require(!machine.Advance() && machine.Ports.NextEvent == 21,
            "Real-time HLT must wait for its host-driven deadline.");
        machine.SynchronizeClock(2099);
        Require(!machine.Advance(), "IRQ0 must wait for terminal count.");
        machine.SynchronizeClock(2100);
        Require(machine.Advance() && machine.Processor.Eip == 0x100 && !machine.Processor.Halted,
            "The due IRQ must wake HLT and enter the handler on the next CPU boundary.");
        Require(machine.Advance() && machine.Processor.GeneralRegisters[0] == 0x1234 + 1600,
            "RDTSC must see the guest-set value plus host-clock elapsed time.");
    }

    public static void RealtimeOverdueEventsCoalesce()
    {
        foreach (byte mode in new byte[] { 0x34, 0x36 })
        {
            var realtime = new AtMachine(2, realtime: true);
            var reference = new AtPortBus(new BoardMemory(2));
            foreach (AtPortBus ports in new[] { realtime.Ports, reference })
            {
                ports.Write(0x21, 1, 0xfe);
                ports.Write(0x43, 1, mode);
                ports.Write(0x40, 1, 5);
                ports.Write(0x40, 1, 0);
            }
            realtime.SynchronizeClock(4 * AtMachine.TimeStampTicksPerClock);
            reference.AdvanceTo(4);
            foreach (AtPortBus ports in new[] { realtime.Ports, reference })
            {
                ports.Write(0x40, 1, 7); // Reload while running.
                ports.Write(0x40, 1, 0);
            }

            for (ulong tick = 202; tick < 216; tick++)
            {
                realtime.SynchronizeClock(tick * AtMachine.TimeStampTicksPerClock);
                reference.AdvanceTo(tick);
                foreach (AtPortBus ports in new[] { realtime.Ports, reference })
                {
                    ports.Write(0x43, 1, 0xc2); // Latch count and status.
                }
                Require(realtime.Ports.NextEvent == reference.NextEvent, "Catch-up must preserve PIT phase.");
                for (int part = 0; part < 3; part++)
                    Require(realtime.Ports.Read(0x40, 1) == reference.Read(0x40, 1),
                        "Catch-up must preserve latched PIT count and status.");
            }

            Require(realtime.Ports.Pic.InterruptPending && realtime.Ports.Pic.Acknowledge() == 8,
                "Overdue PIT rising edges must latch IRQ0.");
            realtime.Ports.Write(0x20, 1, 0x20);
            Require(!realtime.Ports.Pic.InterruptPending, "Missed periodic edges must coalesce in the PIC.");
        }
    }

    public static void RealtimePeripheralsShareDeadlines()
    {
        var epoch = new DateTime(2026, 1, 1, 12, 34, 56, DateTimeKind.Utc);
        var machine = new AtMachine(2, utcEpoch: epoch, disk: new IdentifyDisk(), realtime: true);
        AtPortBus ports = machine.Ports;
        ports.Write(0x3fb, 1, 0x80);
        ports.Write(0x3f8, 1, 1);
        ports.Write(0x3f9, 1, 0);
        ports.Write(0x3fb, 1, 3);
        ports.Write(0x3f8, 1, 0xa5);
        ports.Write(0x1f7, 1, 0xec);
        ports.Write(0x70, 1, 0);
        Require(ports.Read(0x71, 1) == 0x56, "The RTC must start at the supplied UTC epoch.");
        Require(ports.NextWakeEvent == 1, "ATA must provide the first wake deadline.");

        machine.SynchronizeClock(99);
        Require((ports.Read(0x3f6, 1) & 0x80) != 0 && !ports.TryReadSerialOutput(out _),
            "ATA and UART must stay busy before their deadlines.");
        machine.SynchronizeClock(100);
        Require((ports.Read(0x3f6, 1) & 0x88) == 8, "ATA must assert DRQ after one board tick.");
        Require(ports.NextWakeEvent == 104, "A 115200-baud 8N1 character takes 104 board ticks.");
        machine.SynchronizeClock(10399);
        Require(!ports.TryReadSerialOutput(out _), "COM1 must hold the character until the deadline.");
        machine.SynchronizeClock(10400);
        Require(ports.TryReadSerialOutput(out byte serial) && serial == 0xa5,
            "COM1 must complete the character on the shared clock.");

        machine.SynchronizeClock(AtMachine.TimeStampRate - 1);
        Require(ports.Read(0x71, 1) == 0x56, "RTC seconds must wait for the oscillator boundary.");
        machine.SynchronizeClock(AtMachine.TimeStampRate);
        Require(ports.Read(0x71, 1) == 0x57 && machine.Tick == AtMachine.ClockRate,
            "RTC and motherboard ticks must agree at 119,318,200 TSC ticks.");
    }

    private sealed class IdentifyDisk : IAtaDisk
    {
        public uint SectorCount => 16;
        public void ReadSector(uint lba, Span<byte> destination) => throw new NotSupportedException();
        public void WriteSector(uint lba, ReadOnlySpan<byte> source) => throw new NotSupportedException();
        public void Flush() => throw new NotSupportedException();
    }

    private static List<(ulong Tick, ulong Tsc, uint Eip, bool Halted)> RunClockRom()
    {
        byte[] rom = new byte[65_536];
        new byte[] { 0xea, 0, 0, 0, 0xf0 }.CopyTo(rom, 0xfff0);
        new byte[] { 0xbc, 0, 0x80, 0xfb, 0xf4, 0x0f, 0x31, 0xfa, 0xf4 }.CopyTo(rom, 0);
        new byte[] { 0xb0, 0x20, 0xe6, 0x20, 0xcf }.CopyTo(rom, 0x100);
        var machine = new AtMachine(2, rom);
        machine.Memory.LoadRam(8 * 4, [0, 1, 0, 0xf0]);
        machine.Ports.Write(0x21, 1, 0xfe);
        machine.Ports.Write(0x43, 1, 0x30);
        machine.Ports.Write(0x40, 1, 20);
        machine.Ports.Write(0x40, 1, 0);
        var trace = new List<(ulong, ulong, uint, bool)>();
        while (machine.Advance())
        {
            Require(trace.Count < 20, $"The timer fixture must stop at its second halt. Trace: {string.Join(", ", trace)}");
            trace.Add((machine.Tick, machine.Processor.TimeStampCounter, machine.Processor.Eip, machine.Processor.Halted));
            Require(machine.Processor.TimeStampCounter / AtMachine.TimeStampTicksPerClock == machine.Tick, "The timestamp counter must track virtual time.");
        }

        Require(machine.Processor.GeneralRegisters[0] == 2104, "RDTSC must observe the pre-retirement timestamp.");
        return trace;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
