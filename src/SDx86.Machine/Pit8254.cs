namespace SDx86.Machine;

/// <summary>Three 8254 counters advanced by absolute ticks of the AT timer clock.</summary>
public sealed class Pit8254
{
    private readonly Counter[] counters;
    private ulong now;

    public Pit8254(Action<bool> irq0)
    {
        ArgumentNullException.ThrowIfNull(irq0);
        counters = [new Counter(true, irq0), new Counter(true), new Counter(false)];
    }

    public ulong? NextEvent
    {
        get
        {
            ulong? next = null;
            foreach (Counter counter in counters)
            {
                if (counter.Deadline is ulong candidate && (next is null || candidate < next))
                    next = candidate;
            }
            return next;
        }
    }

    public bool RefreshOutput => counters[1].Output;
    public bool SpeakerOutput => counters[2].Output;
    internal ulong? NextIrqChannelEvent => counters[0].Deadline;

    public void AdvanceTo(ulong tick) => AdvanceTo(tick, coalescePeriods: false);

    internal void AdvanceTo(ulong tick, bool coalescePeriods)
    {
        if (tick < now)
            throw new ArgumentOutOfRangeException(nameof(tick), "Virtual time cannot go backwards.");

        while (NextEvent is ulong deadline && deadline <= tick)
        {
            foreach (Counter counter in counters)
            {
                if (counter.Deadline == deadline)
                {
                    counter.Advance(deadline);
                    if (coalescePeriods)
                        counter.SkipRepeatedPeriods(tick);
                }
            }
        }
        now = tick;
    }

    public byte Read(int register)
    {
        if ((uint)register > 3)
            throw new ArgumentOutOfRangeException(nameof(register));
        return register < 3 ? counters[register].Read(now) : byte.MaxValue;
    }

    public void Write(int register, byte value)
    {
        if ((uint)register > 3)
            throw new ArgumentOutOfRangeException(nameof(register));
        if (register < 3)
        {
            counters[register].Write(value, now);
            return;
        }

        int channel = value >> 6;
        if (channel != 3)
        {
            int access = (value >> 4) & 3;
            if (access == 0)
                counters[channel].LatchCount(now);
            else
                counters[channel].Configure(access, (value >> 1) & 7, (value & 1) != 0);
            return;
        }

        for (int index = 0; index < counters.Length; index++)
        {
            if ((value & (2 << index)) == 0)
                continue;
            if ((value & 0x20) == 0)
                counters[index].LatchCount(now);
            if ((value & 0x10) == 0)
                counters[index].LatchStatus();
        }
    }

    public void SetSpeakerGate(bool enabled) => counters[2].SetGate(enabled, now);

    private sealed class Counter
    {
        private enum Phase
        {
            Idle, Load, Counting, Pulse, PeriodHigh, PeriodLow
        }

        private readonly Action<bool>? outputChanged;
        private bool gate;
        private int access = 3;
        private int mode;
        private bool bcd;
        private bool nullCount = true;
        private bool programmed;
        private bool writeHigh;
        private bool readHigh;
        private byte firstWrite;
        private ushort? latchedCount;
        private bool latchedHigh;
        private byte? latchedStatus;
        private uint reload;
        private uint activeReload;
        private uint heldCount;
        private bool paused;
        private ulong? terminalAt;
        private Phase phase;

        public Counter(bool gate, Action<bool>? outputChanged = null)
        {
            this.gate = gate;
            this.outputChanged = outputChanged;
        }

        public ulong? Deadline { get; private set; }
        public bool Output { get; private set; }

        public void Configure(int access, int mode, bool bcd)
        {
            this.access = access;
            this.mode = mode is 6 or 7 ? mode - 4 : mode;
            this.bcd = bcd;
            nullCount = true;
            programmed = writeHigh = readHigh = paused = false;
            terminalAt = null;
            latchedCount = null;
            latchedStatus = null;
            Stop();
            SetOutput(this.mode != 0);
        }

        public void Write(byte value, ulong now)
        {
            ushort encoded;
            if (access == 3 && !writeHigh)
            {
                firstWrite = value;
                writeHigh = true;
                if (mode == 0)
                {
                    heldCount = CurrentCount(now);
                    Stop();
                    paused = false;
                    terminalAt = null;
                    SetOutput(false);
                }
                return;
            }

            if (access == 3)
                encoded = (ushort)(firstWrite | (value << 8));
            else if (access == 2)
                encoded = (ushort)(value << 8);
            else
                encoded = value;

            writeHigh = false;
            reload = DecodeCount(encoded);
            if (mode is 2 or 3 && reload == 1)
                reload = 2; // The periodic modes require a count of at least two.
            programmed = nullCount = true;
            if (mode is 0 or 4 || (mode is 2 or 3 && gate && phase == Phase.Idle))
                ScheduleLoad(now);
        }

        public void SetGate(bool value, ulong now)
        {
            if (gate == value)
                return;
            gate = value;
            if (mode is 1 or 5)
            {
                if (gate && programmed)
                    ScheduleLoad(now);
            }
            else if (mode is 2 or 3)
            {
                if (!gate)
                {
                    heldCount = CurrentCount(now);
                    Stop();
                    SetOutput(true);
                }
                else if (programmed)
                    ScheduleLoad(now);
            }
            else if (!gate && phase == Phase.Counting)
            {
                heldCount = CurrentCount(now);
                Stop();
                paused = true;
            }
            else if (gate && paused)
            {
                paused = false;
                SetPhase(Phase.Counting, now, heldCount);
            }
        }

        public void Advance(ulong tick)
        {
            switch (phase)
            {
                case Phase.Load:
                    StartCount(tick);
                    break;
                case Phase.Counting:
                    heldCount = 0;
                    terminalAt = tick;
                    if (mode is 4 or 5)
                    {
                        SetOutput(false);
                        SetPhase(Phase.Pulse, tick, 1);
                    }
                    else
                    {
                        SetOutput(true);
                        Stop();
                    }
                    break;
                case Phase.Pulse:
                    SetOutput(true);
                    Stop();
                    break;
                case Phase.PeriodHigh:
                    SetOutput(false);
                    if (mode == 3)
                    {
                        activeReload = reload;
                        nullCount = false;
                    }
                    SetPhase(Phase.PeriodLow, tick, mode == 2 ? 1 : activeReload / 2);
                    break;
                case Phase.PeriodLow:
                    StartCount(tick);
                    break;
            }
        }

        public void SkipRepeatedPeriods(ulong target)
        {
            if (phase != Phase.PeriodHigh || reload != activeReload || Deadline is not ulong edge)
                return;

            // Leave one due rising edge for the normal transition path to latch in the PIC.
            // Each additional complete period returns to the same output and counter phase.
            ulong periodStart = edge - (mode == 2 ? activeReload - 1 : (activeReload + 1) / 2);
            ulong periods = (target - periodStart) / activeReload;
            if (periods > 1)
                Deadline = edge + (periods - 1) * activeReload;
        }

        private void StartCount(ulong tick)
        {
            activeReload = reload;
            nullCount = false;
            terminalAt = null;
            if (mode is 2 or 3)
            {
                SetOutput(true);
                SetPhase(Phase.PeriodHigh, tick, mode == 2 ? activeReload - 1 : (activeReload + 1) / 2);
                return;
            }

            SetOutput(mode is 4 or 5);
            if (!gate && mode is 0 or 4)
            {
                heldCount = activeReload;
                paused = true;
                Stop();
                return;
            }

            SetPhase(Phase.Counting, tick, activeReload);
        }

        public byte Read(ulong now)
        {
            if (latchedStatus is byte status)
            {
                latchedStatus = null;
                return status;
            }

            if (latchedCount is ushort snapshot)
            {
                byte part = ReadPart(snapshot, ref latchedHigh);
                if (!latchedHigh)
                    latchedCount = null;
                return part;
            }
            return ReadPart(EncodeCount(CurrentCount(now)), ref readHigh);
        }

        public void LatchCount(ulong now)
        {
            if (latchedCount is null)
            {
                latchedCount = EncodeCount(CurrentCount(now));
                latchedHigh = false;
            }
        }

        public void LatchStatus()
        {
            latchedStatus ??= (byte)((Output ? 0x80 : 0) | (nullCount ? 0x40 : 0) |
                (access << 4) | (mode << 1) | (bcd ? 1 : 0));
        }

        private byte ReadPart(ushort value, ref bool high)
        {
            if (access == 1)
                return (byte)value;
            if (access == 2)
                return (byte)(value >> 8);

            byte result = high ? (byte)(value >> 8) : (byte)value;
            high = !high;
            return result;
        }

        private uint CurrentCount(ulong now)
        {
            if (Deadline is ulong deadline && phase is Phase.Counting or Phase.PeriodHigh or Phase.PeriodLow)
            {
                uint remaining = (uint)(deadline - now);
                if (mode == 2)
                    return phase == Phase.PeriodHigh ? remaining + 1 : 1;
                if (mode == 3)
                {
                    if (phase == Phase.PeriodHigh && (activeReload & 1) != 0)
                        remaining--;
                    return remaining * 2;
                }
                return remaining;
            }

            if (terminalAt is ulong terminal)
            {
                uint modulus = bcd ? 10_000u : 65_536u;
                return (modulus - (uint)((now - terminal) % modulus)) % modulus;
            }
            return heldCount;
        }

        private uint DecodeCount(ushort encoded)
        {
            if (encoded == 0)
                return bcd ? 10_000u : 65_536u;
            if (!bcd)
                return encoded;
            return (uint)((encoded & 15) + 10 * ((encoded >> 4) & 15) +
                100 * ((encoded >> 8) & 15) + 1_000 * (encoded >> 12));
        }

        private ushort EncodeCount(uint count)
        {
            if (!bcd)
                return (ushort)count;
            uint digits = count % 10 | ((count / 10 % 10) << 4) |
                ((count / 100 % 10) << 8) | ((count / 1_000 % 10) << 12);
            return (ushort)digits;
        }

        private void ScheduleLoad(ulong now)
        {
            paused = false;
            SetPhase(Phase.Load, now, 1);
        }

        private void SetPhase(Phase next, ulong now, uint ticks)
        {
            phase = next;
            Deadline = checked(now + ticks);
        }

        private void Stop()
        {
            phase = Phase.Idle;
            Deadline = null;
        }

        private void SetOutput(bool value)
        {
            if (Output == value)
                return;
            Output = value;
            outputChanged?.Invoke(value);
        }
    }
}
