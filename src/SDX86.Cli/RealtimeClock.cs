using System.Diagnostics;
using SDX86.Core;

internal sealed class RealtimeClock
{
    private readonly long start = Stopwatch.GetTimestamp();

    public DateTime UtcEpoch { get; } = DateTime.UtcNow;

    public ulong ElapsedTimeStampTicks =>
        (ulong)((UInt128)(Stopwatch.GetTimestamp() - start) * AtMachine.TimeStampRate /
            (ulong)Stopwatch.Frequency);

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
