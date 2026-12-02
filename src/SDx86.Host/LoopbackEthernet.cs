using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace SDx86.Host;

internal sealed class LoopbackEthernet : IRawEthernetDevice
{
    private readonly Socket socket;
    // Receive the whole datagram so oversized frames are dropped, even on stacks that truncate UDP.
    private readonly byte[] incoming = new byte[65507];

    private LoopbackEthernet(Socket socket) => this.socket = socket;

    public static LoopbackEthernet Open(string ports)
    {
        string[] pair = ports.Split(':');
        if (pair.Length != 2 ||
            !ushort.TryParse(pair[0], NumberStyles.None, CultureInfo.InvariantCulture, out ushort local) ||
            !ushort.TryParse(pair[1], NumberStyles.None, CultureInfo.InvariantCulture, out ushort peer) ||
            local == 0 || peer == 0 || local == peer)
            throw new ArgumentException("Use loopback:LOCAL_PORT:PEER_PORT with two distinct UDP ports.");

        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            socket.Bind(new IPEndPoint(IPAddress.Loopback, local));
            socket.Connect(new IPEndPoint(IPAddress.Loopback, peer));
            return new LoopbackEthernet(socket);
        }
        catch (SocketException error)
        {
            socket.Dispose();
            throw new IOException($"Could not open the loopback Ethernet transport. {error.Message}", error);
        }
    }

    public async ValueTask<int> ReadFrame(byte[] buffer, CancellationToken cancellation)
    {
        try
        {
            while (true)
            {
                int count = await socket.ReceiveAsync(incoming.AsMemory(), SocketFlags.None, cancellation);
                if (count == 0 || count > buffer.Length)
                    continue;
                incoming.AsSpan(0, count).CopyTo(buffer);
                return count;
            }
        }
        catch (SocketException error)
        {
            throw new IOException($"Could not receive a loopback Ethernet frame. {error.Message}", error);
        }
    }

    public async ValueTask WriteFrame(byte[] frame, CancellationToken cancellation)
    {
        try
        {
            int count = await socket.SendAsync(frame.AsMemory(), SocketFlags.None, cancellation);
            if (count != frame.Length)
                throw new IOException("The loopback Ethernet transport sent an incomplete frame.");
        }
        catch (SocketException error)
        {
            throw new IOException($"Could not send a loopback Ethernet frame. {error.Message}", error);
        }
    }

    public void Dispose() => socket.Dispose();
}
