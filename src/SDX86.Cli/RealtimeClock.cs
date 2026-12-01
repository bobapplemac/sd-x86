using System.Diagnostics;
using SDX86.Core;

internal sealed class RealtimeClock
{
    private readonly long start = Stopwatch.GetTimestamp();

    public ulong ElapsedTimeStampTicks =>
        (ulong)((UInt128)(Stopwatch.GetTimestamp() - start) * AtMachine.TimeStampRate /
            (ulong)Stopwatch.Frequency);

    public TimeSpan DelayUntil(ulong deviceTick)
    {
        ulong deadline = checked(deviceTick * AtMachine.TimeStampTicksPerClock);
        ulong elapsed = ElapsedTimeStampTicks;
        if (elapsed >= deadline)
            return TimeSpan.Zero;

        // Round up to the delay API's millisecond granularity. The next clock sample
        // measures the actual wait, including timer and scheduling latency.
        return TimeSpan.FromMilliseconds(Math.Ceiling((deadline - elapsed) * 1000.0 / AtMachine.TimeStampRate));
    }
}
