using Turtel.X86;

namespace SDX86.Core;

/// <summary>Runs one processor and the AT devices on an explicit virtual clock.</summary>
public sealed class AtMachine
{
    public const uint ClockRate = Uart16550A.BoardClockHz;
    public const uint TimeStampTicksPerClock = 100;

    private uint clocksIntoTick;
    private bool nmiPending;

    public AtMachine(int ramMiB = BoardMemory.DefaultRamMiB, ReadOnlySpan<byte> systemRom = default,
        DateTime? utcEpoch = null, IAtaDisk? disk = null, bool enableEthernet = false)
    {
        Memory = new BoardMemory(ramMiB, systemRom);
        Ports = new AtPortBus(Memory, utcEpoch, disk, enableEthernet);
        Processor = new Processor(Memory, Ports);
    }

    public BoardMemory Memory { get; }
    public AtPortBus Ports { get; }
    public Processor Processor { get; }
    public ulong Tick { get; private set; }

    /// <summary>Latches a board NMI request for delivery at an eligible boundary.</summary>
    public void RequestNmi() => nmiPending = true;

    /// <summary>Processes one CPU boundary or an idle device deadline.</summary>
    /// <returns>Whether virtual execution could advance without new host input.</returns>
    public bool Advance()
    {
        if (Ports.ConsumeResetRequest() || Processor.Shutdown)
        {
            Memory.A20Enabled = true;
            Processor.Reset();
            Ports.UpdateFloatingPointError(active: false);
            AdvanceCpuBoundary();
            return true;
        }

        Processor.SetLegacyFloatingPointErrorIgnored(Ports.IgnoreFloatingPointError);
        if (nmiPending && !Ports.NmiMasked && Processor.DeliverNonMaskableInterrupt())
        {
            nmiPending = false;
            AdvanceCpuBoundary();
            return true;
        }

        if (Processor.CanAcceptMaskableInterrupt && Ports.Pic.InterruptPending)
        {
            Processor.DeliverMaskableInterrupt(Ports.Pic.Acknowledge());
            AdvanceCpuBoundary();
            return true;
        }

        if (Processor.Halted || Processor.WaitingForFloatingPoint)
        {
            if (Ports.NextEvent is not ulong deadline)
                return false;

            ulong elapsed = unchecked((deadline - Tick) * TimeStampTicksPerClock - clocksIntoTick);
            Processor.AdvanceTimeStampCounter(elapsed);
            clocksIntoTick = 0;
            AdvanceDevices(deadline);
            return true;
        }

        Processor.Step();
        Ports.UpdateFloatingPointError(Processor.LegacyFloatingPointError);
        AdvanceCpuBoundary();
        return true;
    }

    private void AdvanceCpuBoundary()
    {
        Processor.AdvanceTimeStampCounter(1);
        clocksIntoTick++;
        if (clocksIntoTick == TimeStampTicksPerClock)
        {
            clocksIntoTick = 0;
            AdvanceDevices(checked(Tick + 1));
        }
    }

    private void AdvanceDevices(ulong next)
    {
        Tick = next;
        Ports.AdvanceTo(next);
    }
}
