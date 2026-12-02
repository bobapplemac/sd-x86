namespace SDx86.Machine;

/// <summary>AT CMOS and RTC calendar driven by a 32,768 Hz oscillator.</summary>
public sealed class Rtc146818
{
    private const uint OscillatorHz = 32_768;
    private const byte PeriodicFlag = 0x40;
    private const byte AlarmFlag = 0x20;
    private const byte UpdateFlag = 0x10;
    private const byte UpdateInhibit = 0x80;

    private readonly byte[] cmos = new byte[128];
    private readonly Action<bool> irq8;
    private DateTime calendar;
    private ulong now;
    private byte events;
    private bool interruptAsserted;

    public Rtc146818(Action<bool> irq8, DateTime? utcEpoch = null)
    {
        ArgumentNullException.ThrowIfNull(irq8);
        this.irq8 = irq8;
        calendar = utcEpoch ?? new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        if (calendar.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Supply the RTC epoch in UTC.", nameof(utcEpoch));

        cmos[0x0a] = 0x26; // 32.768 kHz crystal, 1,024 Hz periodic rate.
        cmos[0x0b] = 0x02; // BCD and 24-hour time.
        StoreCalendar();
    }

    public ulong? NextEvent
    {
        get
        {
            if (!OscillatorRunning)
                return null;

            ulong osc = ToOscillatorTicks(now);
            uint period = PeriodicPeriod;
            ulong? next = null;
            if (period != 0 && (cmos[0x0b] & PeriodicFlag) != 0 && (events & PeriodicFlag) == 0)
                next = ToBoardTick((osc / period + 1) * period);

            if (!UpdatesInhibited && (cmos[0x0b] & (AlarmFlag | UpdateFlag) & ~events) != 0)
            {
                ulong second = ToBoardTick((osc / OscillatorHz + 1) * OscillatorHz);
                if (next is null || second < next)
                    next = second;
            }
            return next;
        }
    }

    private bool OscillatorRunning => (cmos[0x0a] & 0x70) == 0x20;
    private bool UpdatesInhibited => (cmos[0x0b] & UpdateInhibit) != 0;
    private bool BinaryMode => (cmos[0x0b] & 4) != 0;
    private bool Hours24 => (cmos[0x0b] & 2) != 0;

    private uint PeriodicPeriod
    {
        get
        {
            int select = cmos[0x0a] & 15;
            if (select == 0)
                return 0;
            if (select < 3)
                select += 7;
            return 1u << (select - 1);
        }
    }

    public byte Read(int register)
    {
        ValidateRegister(register);
        switch (register)
        {
            case 0x0a:
                bool updateSoon = OscillatorRunning && !UpdatesInhibited &&
                    OscillatorHz - ToOscillatorTicks(now) % OscillatorHz <= 8;
                return (byte)(cmos[0x0a] | (updateSoon ? 0x80 : 0));
            case 0x0c:
                byte status = (byte)(events | (interruptAsserted ? 0x80 : 0));
                events = 0;
                UpdateInterrupt();
                return status;
            case 0x0d:
                return 0x80; // Valid calendar and CMOS power.
            default:
                return cmos[register];
        }
    }

    public void Write(int register, byte value)
    {
        ValidateRegister(register);
        switch (register)
        {
            case 0x0a:
                cmos[0x0a] = (byte)(value & 0x7f);
                break;
            case 0x0b:
                bool haltedCalendar = UpdatesInhibited;
                cmos[0x0b] = value;
                if (haltedCalendar && !UpdatesInhibited)
                    LoadCalendar();
                if (!UpdatesInhibited || !haltedCalendar)
                    StoreCalendar();
                UpdateInterrupt();
                break;
            case 0x0c or 0x0d:
                break; // Read-only status.
            default:
                cmos[register] = value;
                if (!UpdatesInhibited && register is 0 or 2 or 4 or >= 6 and <= 9 or 0x32)
                    LoadCalendar();
                break;
        }
    }

    public void AdvanceTo(ulong tick)
    {
        if (tick < now)
            throw new ArgumentOutOfRangeException(nameof(tick), "Virtual time cannot go backwards.");
        if (!OscillatorRunning || tick == now)
        {
            now = tick;
            return;
        }

        ulong previous = ToOscillatorTicks(now);
        ulong current = ToOscillatorTicks(tick);
        now = tick;
        uint period = PeriodicPeriod;
        if (period != 0 && current / period != previous / period)
            events |= PeriodicFlag;

        ulong seconds = current / OscillatorHz - previous / OscillatorHz;
        if (!UpdatesInhibited && seconds != 0)
        {
            if ((events & AlarmFlag) == 0)
            {
                DateTime candidate = calendar;
                // The alarm fields repeat daily. One day's candidates cover any larger jump.
                for (ulong index = 0; index < Math.Min(seconds, 86_400UL); index++)
                {
                    candidate = AdvanceCalendar(candidate, 1);
                    if (AlarmMatches(candidate))
                    {
                        events |= AlarmFlag;
                        break;
                    }
                }
            }
            calendar = AdvanceCalendar(calendar, seconds);
            StoreCalendar();
            events |= UpdateFlag;
        }
        UpdateInterrupt();
    }

    private static DateTime AdvanceCalendar(DateTime value, ulong seconds)
    {
        // The board's century extension cycles through Gregorian years 0001–9999.
        const long ticksPerSecond = TimeSpan.TicksPerSecond;
        ulong secondsUntilWrap = (ulong)((DateTime.MaxValue.Ticks - value.Ticks) / ticksPerSecond) + 1;
        if (seconds < secondsUntilWrap)
            return value.AddSeconds(seconds);

        ulong calendarSeconds = (ulong)(DateTime.MaxValue.Ticks / ticksPerSecond) + 1;
        ulong wrappedSeconds = (seconds - secondsUntilWrap) % calendarSeconds;
        return new DateTime((long)wrappedSeconds * ticksPerSecond + value.Ticks % ticksPerSecond, DateTimeKind.Utc);
    }

    private bool AlarmMatches(DateTime candidate) =>
        AlarmFieldMatches(cmos[1], EncodeNumber(candidate.Second)) &&
        AlarmFieldMatches(cmos[3], EncodeNumber(candidate.Minute)) &&
        AlarmFieldMatches(cmos[5], EncodeHour(candidate.Hour));

    private static bool AlarmFieldMatches(byte programmed, byte current) =>
        (programmed & 0xc0) == 0xc0 || programmed == current;

    private void StoreCalendar()
    {
        cmos[0] = EncodeNumber(calendar.Second);
        cmos[2] = EncodeNumber(calendar.Minute);
        cmos[4] = EncodeHour(calendar.Hour);
        cmos[6] = EncodeNumber((int)calendar.DayOfWeek + 1);
        cmos[7] = EncodeNumber(calendar.Day);
        cmos[8] = EncodeNumber(calendar.Month);
        cmos[9] = EncodeNumber(calendar.Year % 100);
        cmos[0x32] = EncodeNumber(calendar.Year / 100);
    }

    private void LoadCalendar()
    {
        int year = DecodeNumber(cmos[0x32]) * 100 + DecodeNumber(cmos[9]);
        int month = DecodeNumber(cmos[8]);
        int day = DecodeNumber(cmos[7]);
        int hour = DecodeNumber((byte)(cmos[4] & 0x7f));
        if (!Hours24)
            hour = hour % 12 + ((cmos[4] & 0x80) == 0 ? 0 : 12);
        int minute = DecodeNumber(cmos[2]);
        int second = DecodeNumber(cmos[0]);
        if (year is < 1 or > 9999 || month is < 1 or > 12 ||
            day < 1 || day > DateTime.DaysInMonth(year, month) ||
            hour > 23 || minute > 59 || second > 59)
            return;

        calendar = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Utc);
    }

    private byte EncodeHour(int hour)
    {
        if (Hours24)
            return EncodeNumber(hour);

        int clockHour = hour % 12;
        return (byte)(EncodeNumber(clockHour == 0 ? 12 : clockHour) | (hour >= 12 ? 0x80 : 0));
    }

    private byte EncodeNumber(int value) =>
        BinaryMode ? (byte)value : (byte)(((value / 10) << 4) | (value % 10));

    private int DecodeNumber(byte value) =>
        BinaryMode ? value : ((value >> 4) * 10) + (value & 15);

    private void UpdateInterrupt()
    {
        bool asserted = (events & cmos[0x0b] & (PeriodicFlag | AlarmFlag | UpdateFlag)) != 0;
        if (asserted != interruptAsserted)
        {
            interruptAsserted = asserted;
            irq8(asserted);
        }
    }

    private static ulong ToOscillatorTicks(ulong tick)
    {
        uint frequency = AtMachine.ClockRate;
        return (tick / frequency) * OscillatorHz + (tick % frequency) * OscillatorHz / frequency;
    }

    private static ulong ToBoardTick(ulong oscillatorTick)
    {
        uint frequency = AtMachine.ClockRate;
        return checked((oscillatorTick / OscillatorHz) * frequency +
            ((oscillatorTick % OscillatorHz) * frequency + OscillatorHz - 1) / OscillatorHz);
    }

    private static void ValidateRegister(int register)
    {
        if ((uint)register >= 128)
            throw new ArgumentOutOfRangeException(nameof(register));
    }
}
