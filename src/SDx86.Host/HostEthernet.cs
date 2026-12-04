using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;

namespace SDx86.Host;

internal interface IRawEthernetDevice : IDisposable
{
    ValueTask<int> ReadFrame(byte[] buffer, CancellationToken cancellation);
    ValueTask WriteFrame(byte[] frame, CancellationToken cancellation);
}

internal sealed class HostEthernet : IAsyncDisposable
{
    private readonly IRawEthernetDevice device;
    private readonly CancellationTokenSource stop = new();
    private readonly Channel<byte[]> ingress = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(64)
    {
        SingleReader = true,
        SingleWriter = true,
        FullMode = BoundedChannelFullMode.DropWrite,
    });
    private readonly Task receiver;

    private HostEthernet(IRawEthernetDevice device)
    {
        this.device = device;
        FrameAvailable = ingress.Reader.WaitToReadAsync(stop.Token).AsTask();
        receiver = Task.Run(ReceiveFrames);
    }

    public Task<bool> FrameAvailable { get; private set; }

    public static bool IsTap(string address) => address.StartsWith("tap:", StringComparison.Ordinal) ||
        address.StartsWith("tap-windows:", StringComparison.Ordinal);

    public static HostEthernet Open(string address)
    {
        if (address.StartsWith("tap:", StringComparison.Ordinal) && OperatingSystem.IsLinux())
            return new HostEthernet(LinuxTap.Open(address[4..]));
        if (address.StartsWith("tap-windows:", StringComparison.Ordinal) && OperatingSystem.IsWindows())
            return new HostEthernet(WindowsTap.Open(address[12..]));
        if (address.StartsWith("loopback:", StringComparison.Ordinal))
            return new HostEthernet(LoopbackEthernet.Open(address[9..]));
        throw new ArgumentException("Use tap:INTERFACE, tap-windows:GUID, or loopback:LOCAL_PORT:PEER_PORT for --network.");
    }

    public bool TryReadFrame([NotNullWhen(true)] out byte[]? frame)
    {
        // The guest thread is the only reader. A ready task stays ready until it takes a frame.
        if (FrameAvailable.IsCompleted && FrameAvailable.GetAwaiter().GetResult() &&
            ingress.Reader.TryRead(out frame))
        {
            FrameAvailable = ingress.Reader.WaitToReadAsync(stop.Token).AsTask();
            return true;
        }
        frame = null;
        return false;
    }

    public ValueTask Send(byte[] frame, CancellationToken cancellation) => device.WriteFrame(frame, cancellation);

    private async Task ReceiveFrames()
    {
        var buffer = new byte[2048];
        try
        {
            while (!stop.IsCancellationRequested)
            {
                int count = await device.ReadFrame(buffer, stop.Token);
                if (count == 0)
                    throw new IOException("The Ethernet adapter stopped receiving frames.");
                ingress.Writer.TryWrite(buffer.AsSpan(0, count).ToArray());
            }
            ingress.Writer.TryComplete();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            ingress.Writer.TryComplete();
        }
        catch (Exception error)
        {
            ingress.Writer.TryComplete(error);
        }
    }

    public async ValueTask DisposeAsync()
    {
        stop.Cancel();
        await receiver;
        device.Dispose();
        stop.Dispose();
    }
}
