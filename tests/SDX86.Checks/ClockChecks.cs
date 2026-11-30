using SDX86.Core;

internal static class ClockChecks
{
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

    public static void HaltFastForwardAndTimestampReplay()
    {
        var first = RunClockRom();
        var second = RunClockRom();
        Require(first.SequenceEqual(second), "Two runs with the same initial state must produce identical boundaries.");
        Require(first.Contains((21UL, 2100UL, 5u, true)) && first.Contains((21UL, 2101UL, 256u, false)),
            "The halted processor must fast-forward to IRQ0 and enter its handler on the next boundary.");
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
