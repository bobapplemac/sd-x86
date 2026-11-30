using Turtel.X86;

namespace SDX86.Core;

/// <summary>Runs one processor and the AT devices on an explicit virtual clock.</summary>
public sealed class AtMachine
{
    public const uint ClockRate = Uart16550A.BoardClockHz;
    public const uint TimeStampTicksPerClock = 100;

    public AtMachine(int ramMiB = BoardMemory.DefaultRamMiB, ReadOnlySpan<byte> systemRom = default,
        DateTime? utcEpoch = null)
    {
        Memory = new BoardMemory(ramMiB, systemRom);
        Ports = new AtPortBus(Memory, utcEpoch);
        Processor = new Processor(Memory, Ports);
    }

    public BoardMemory Memory { get; }
    public AtPortBus Ports { get; }
    public Processor Processor { get; }
    public ulong Tick { get; private set; }

    /// <summary>Processes one CPU boundary or an idle device deadline.</summary>
    /// <returns>Whether virtual execution could advance without new host input.</returns>
    public bool Advance()
    {
        if (Ports.ConsumeResetRequest() || Processor.Shutdown)
        {
            Memory.A20Enabled = true;
            Processor.Reset();
            AdvanceClock(checked(Tick + 1));
            return true;
        }

        if (Processor.CanAcceptMaskableInterrupt && Ports.Pic.InterruptPending)
        {
            Processor.DeliverMaskableInterrupt(Ports.Pic.Acknowledge());
            AdvanceClock(checked(Tick + 1));
            return true;
        }

        if (Processor.Halted)
        {
            if (Ports.NextEvent is not ulong deadline)
                return false;

            AdvanceClock(deadline);
            return true;
        }

        Processor.Step();
        AdvanceClock(checked(Tick + 1));
        return true;
    }

    private void AdvanceClock(ulong next)
    {
        Processor.AdvanceTimeStampCounter(unchecked((next - Tick) * TimeStampTicksPerClock));
        Tick = next;
        Ports.AdvanceTo(next);
    }
}
