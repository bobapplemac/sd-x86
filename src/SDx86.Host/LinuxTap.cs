using System.Buffers.Binary;
using System.ComponentModel;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SDx86.Host;

internal sealed class LinuxTap : IRawEthernetDevice
{
    private const int OpenReadWrite = 2;
    private const int NonBlocking = 0x800;
    private const int CloseOnExec = 0x80000;
    private const uint TunSetInterface = 0x400454ca;
    private const ushort TapWithoutPacketInformation = 0x1002;
    private const int InterfaceNameBytes = 16;
    private const int Interrupted = 4;
    private const int WouldBlock = 11;
    private readonly SafeFileHandle handle;

    private LinuxTap(SafeFileHandle handle) => this.handle = handle;

    public static LinuxTap Open(string name)
    {
        ValidateName(name);
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64)
            throw new PlatformNotSupportedException("TAP attachment is implemented for Linux x64.");
        if (!NetworkInterface.GetAllNetworkInterfaces().Any(adapter => adapter.Name == name))
            throw new ArgumentException($"Linux TAP interface '{name}' does not exist.");

        int descriptor = OpenDevice("/dev/net/tun", OpenReadWrite | NonBlocking | CloseOnExec);
        if (descriptor < 0)
            throw HostError("open /dev/net/tun", Marshal.GetLastPInvokeError());
        var handle = new SafeFileHandle((nint)descriptor, ownsHandle: true);
        try
        {
            // Linux x64 ifreq starts with the 16-byte name followed by a union containing short flags.
            byte[] request = new byte[40];
            Encoding.ASCII.GetBytes(name, request);
            BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(InterfaceNameBytes), TapWithoutPacketInformation);
            if (Ioctl(handle, TunSetInterface, request) != 0)
                throw HostError($"attach Linux TAP '{name}'", Marshal.GetLastPInvokeError());
            return new LinuxTap(handle);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    public static void ValidateName(string name)
    {
        if (name.Length is 0 or >= InterfaceNameBytes || name is "." or ".." ||
            name.Any(character => character is <= ' ' or >= '\x7f' or '/' or ':'))
            throw new ArgumentException("Supply a Linux TAP interface name of at most 15 ASCII characters without spaces, slashes or colons.");
    }

    public async ValueTask<int> ReadFrame(byte[] buffer, CancellationToken cancellation)
    {
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            nint count = ReadDevice(handle, buffer, (nuint)buffer.Length);
            if (count >= 0)
                return (int)count;
            int error = Marshal.GetLastPInvokeError();
            if (error == Interrupted)
                continue;
            if (error != WouldBlock)
                throw HostError("read Linux TAP frame", error);
            await Task.Delay(2, cancellation);
        }
    }

    public ValueTask WriteFrame(byte[] frame, CancellationToken cancellation)
    {
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            nint count = WriteDevice(handle, frame, (nuint)frame.Length);
            if (count == frame.Length)
                return ValueTask.CompletedTask;
            if (count >= 0)
                throw new IOException("A Linux TAP write accepted only part of a frame.");
            int error = Marshal.GetLastPInvokeError();
            if (error == WouldBlock)
                return ValueTask.CompletedTask; // The nonblocking host link may drop frames.
            if (error != Interrupted)
                throw HostError("write Linux TAP frame", error);
        }
    }

    public void Dispose() => handle.Dispose();

    private static IOException HostError(string operation, int error) =>
        new($"{operation}: {new Win32Exception(error).Message}");

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int OpenDevice(string path, int flags);

    [DllImport("libc", EntryPoint = "ioctl", SetLastError = true)]
    private static extern int Ioctl(SafeFileHandle handle, nuint request, [In, Out] byte[] argument);

    [DllImport("libc", EntryPoint = "read", SetLastError = true)]
    private static extern nint ReadDevice(SafeFileHandle handle, [Out] byte[] buffer, nuint count);

    [DllImport("libc", EntryPoint = "write", SetLastError = true)]
    private static extern nint WriteDevice(SafeFileHandle handle, byte[] buffer, nuint count);
}
