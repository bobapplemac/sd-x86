using System.Diagnostics;
using System.Numerics;
using SDx86.Machine;

namespace SDx86.Host;

internal sealed class RealtimeClock
{
    private static readonly ulong ScaleDivisor =
        (ulong)BigInteger.GreatestCommonDivisor(AtMachine.TimeStampRate, Stopwatch.Frequency);
    private static readonly ulong TscNumerator = AtMachine.TimeStampRate / ScaleDivisor;
    private static readonly ulong HostDenominator = (ulong)Stopwatch.Frequency / ScaleDivisor;
    private static readonly ulong MaxSingleWordElapsed = ulong.MaxValue / TscNumerator;
    private readonly long start = Stopwatch.GetTimestamp();

    public DateTime UtcEpoch { get; } = DateTime.UtcNow;

    public ulong ElapsedTimeStampTicks => ScaleElapsed((ulong)(Stopwatch.GetTimestamp() - start));

    private static ulong ScaleElapsed(ulong elapsed)
    {
        // Reducing the ratio makes the exact single-word product fit for longer runs.
        return elapsed <= MaxSingleWordElapsed
            ? elapsed * TscNumerator / HostDenominator
            : (ulong)((UInt128)elapsed * TscNumerator / HostDenominator);
    }

    public Task WaitUntil(ulong deviceTick, CancellationToken cancellation)
    {
        ulong deadline = checked(deviceTick * AtMachine.TimeStampTicksPerClock);
        if (ElapsedTimeStampTicks >= deadline || cancellation.IsCancellationRequested)
            return Task.CompletedTask;

        return Task.Run(() =>
        {
            // Queueing the native wait also takes time. Sample again on the waiting thread.
            ulong elapsed = ElapsedTimeStampTicks;
            if (elapsed >= deadline || cancellation.IsCancellationRequested)
                return;

            UInt128 ticks = (UInt128)(deadline - elapsed) * TimeSpan.TicksPerSecond;
            long waitTicks = (long)((ticks + AtMachine.TimeStampRate - 1) / AtMachine.TimeStampRate);
            HostDeadline.Wait(TimeSpan.FromTicks(waitTicks), cancellation);
        });
    }
}
