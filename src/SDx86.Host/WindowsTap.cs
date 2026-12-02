using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SDx86.Host;

internal sealed class WindowsTap : IRawEthernetDevice
{
    private const uint GenericReadWrite = 0xc0000000;
    private const uint OpenExisting = 3;
    private const uint FileFlagOverlapped = 0x40000000;
    private const uint SetMediaStatus = 0x00220018;
    private const int ErrorIoPending = 997;
    private readonly FileStream stream;

    private WindowsTap(FileStream stream) => this.stream = stream;

    public static WindowsTap Open(string adapter)
    {
        if (!Guid.TryParse(adapter, out Guid id))
            throw new ArgumentException("Use a TAP-Windows adapter GUID.");

        SafeFileHandle handle = CreateFile($@"\\.\Global\{id:B}.tap", GenericReadWrite, 0, 0,
            OpenExisting, FileFlagOverlapped, 0);
        if (handle.IsInvalid)
        {
            IOException error = LastError("open the TAP-Windows adapter");
            handle.Dispose();
            throw error;
        }

        try
        {
            Connect(handle);
            return new WindowsTap(new FileStream(handle, FileAccess.ReadWrite, bufferSize: 1, isAsync: true));
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    public ValueTask<int> ReadFrame(byte[] buffer, CancellationToken cancellation) =>
        stream.ReadAsync(buffer.AsMemory(), cancellation);

    public ValueTask WriteFrame(byte[] frame, CancellationToken cancellation) =>
        stream.WriteAsync(frame.AsMemory(), cancellation);

    public void Dispose() => stream.Dispose();

    private static void Connect(SafeFileHandle handle)
    {
        using var completed = new EventWaitHandle(false, EventResetMode.ManualReset);
        int operationSize = Marshal.SizeOf<Overlapped>();
        nint storage = Marshal.AllocHGlobal(operationSize + sizeof(int));
        try
        {
            // Both buffers remain valid until the overlapped control request finishes.
            nint status = storage + operationSize;
            Marshal.WriteInt32(status, 1);
            Marshal.StructureToPtr(new Overlapped { Event = completed.SafeWaitHandle.DangerousGetHandle() },
                storage, false);
            if (DeviceIoControl(handle, SetMediaStatus, status, sizeof(int), status, sizeof(int), out _, storage))
                return;
            if (Marshal.GetLastPInvokeError() != ErrorIoPending ||
                !GetOverlappedResult(handle, storage, out _, true))
                throw LastError("connect the TAP-Windows adapter");
        }
        finally
        {
            Marshal.FreeHGlobal(storage);
        }
    }

    private static IOException LastError(string operation)
    {
        var error = new Win32Exception(Marshal.GetLastPInvokeError());
        return new IOException($"Could not {operation}. {error.Message}", error);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Overlapped
    {
        public nuint Internal;
        public nuint InternalHigh;
        public uint Offset;
        public uint OffsetHigh;
        public nint Event;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, nint security,
        uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, nint input, uint inputSize,
        nint output, uint outputSize, out uint bytes, nint operation);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetOverlappedResult(SafeFileHandle handle, nint operation, out uint bytes,
        [MarshalAs(UnmanagedType.Bool)] bool wait);
}
