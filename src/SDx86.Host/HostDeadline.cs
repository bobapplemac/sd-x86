using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SDx86.Host;

internal static class HostDeadline
{
    public static void Wait(TimeSpan duration, CancellationToken cancellation)
    {
        if (OperatingSystem.IsWindows())
            WaitOnWindows(duration, cancellation);
        else if (OperatingSystem.IsLinux() && Environment.Is64BitProcess)
            WaitOnLinux(duration, cancellation);
        else
            WaitInWholeMilliseconds(duration, cancellation);
    }

    private static void WaitOnWindows(TimeSpan duration, CancellationToken cancellation)
    {
        const uint highResolution = 2;
        const uint synchronizeAndModify = 0x00100002;
        using var deadline = new TimerWaitHandle(CreateWaitableTimerEx(IntPtr.Zero, IntPtr.Zero,
            highResolution, synchronizeAndModify));
        SafeWaitHandle timer = deadline.SafeWaitHandle;
        if (timer.IsInvalid)
        {
            if (Marshal.GetLastPInvokeError() != 87) // Older Windows rejects the high-resolution flag.
                throw NativeError("create the waitable timer");
            WaitInWholeMilliseconds(duration, cancellation);
            return;
        }

        long due = -duration.Ticks; // Negative values use relative 100 ns units.
        if (!SetWaitableTimer(timer, in due, 0, IntPtr.Zero, IntPtr.Zero, false))
            throw NativeError("arm the waitable timer");

        WaitHandle.WaitAny([deadline, cancellation.WaitHandle]);
    }

    private static void WaitOnLinux(TimeSpan duration, CancellationToken cancellation)
    {
        const int closeOnExec = 0x80000;
        const short readable = 1;
        const int interrupted = 4;
        int fd = eventfd(0, closeOnExec);
        if (fd < 0)
            throw NativeError("create the deadline cancellation event");
        using var wake = new SafeFileHandle((IntPtr)fd, ownsHandle: true);
        using CancellationTokenRegistration registration = cancellation.Register(() =>
        {
            while (eventfd_write(wake, 1) < 0)
            {
                if (Marshal.GetLastPInvokeError() != interrupted)
                    throw NativeError("signal the deadline cancellation event");
            }
        });

        var poll = new PollDescriptor { Descriptor = fd, Events = readable };
        var timeout = new Timespec
        {
            Seconds = duration.Ticks / TimeSpan.TicksPerSecond,
            Nanoseconds = duration.Ticks % TimeSpan.TicksPerSecond * 100,
        };
        // A signal can end the wait early. The caller resamples the absolute deadline.
        if (ppoll(ref poll, 1, in timeout, IntPtr.Zero) < 0 && Marshal.GetLastPInvokeError() != interrupted)
            throw NativeError("wait for the device deadline");
    }

    private static void WaitInWholeMilliseconds(TimeSpan duration, CancellationToken cancellation) =>
        cancellation.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(Math.Ceiling(duration.TotalMilliseconds)));

    private static IOException NativeError(string operation) =>
        new($"Could not {operation}.", new Win32Exception(Marshal.GetLastPInvokeError()));

    private sealed class TimerWaitHandle : WaitHandle
    {
        public TimerWaitHandle(SafeWaitHandle timer) => SafeWaitHandle = timer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PollDescriptor
    {
        public int Descriptor;
        public short Events;
        public short ReturnedEvents;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Timespec
    {
        public long Seconds;
        public long Nanoseconds;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateWaitableTimerExW", SetLastError = true)]
    private static extern SafeWaitHandle CreateWaitableTimerEx(IntPtr attributes, IntPtr name, uint flags, uint access);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimer(SafeWaitHandle timer, in long due, int period,
        IntPtr completion, IntPtr state, [MarshalAs(UnmanagedType.Bool)] bool resume);

    [DllImport("libc", SetLastError = true)]
    private static extern int eventfd(uint initialValue, int flags);

    [DllImport("libc", SetLastError = true)]
    private static extern int eventfd_write(SafeFileHandle fd, ulong value);

    [DllImport("libc", SetLastError = true)]
    private static extern int ppoll(ref PollDescriptor descriptors, nuint count, in Timespec timeout, IntPtr signalMask);
}
