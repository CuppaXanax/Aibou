using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace Aibou.Networking;

public sealed partial class UdpNetTransport
{
    private bool TrySendRaw(ReadOnlySpan<byte> data, SocketAddress target)
    {
        try
        {
            return _socket.SendTo(data, SocketFlags.None, target) == data.Length;
        }
        catch (SocketException)
        {
            return false;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }
    private int FindPeerByAddress(SocketAddress address)
    {
        for (int i = 1; i < _peers.Length; i++)
        {
            if (_peers[i].Active && SocketAddressesEqual(_peers[i].Address, address))
            {
                return i;
            }
        }

        return 0;
    }
    private int FindFreePeerSlot()
    {
        for (int i = 1; i < _peers.Length; i++)
        {
            if (!_peers[i].Active)
            {
                return i;
            }
        }

        return 0;
    }
    private static bool SocketAddressesEqual(SocketAddress a, SocketAddress b)
    {
        if (a.Size != b.Size)
        {
            return false;
        }

        return a.Buffer.Span.Slice(0, a.Size).SequenceEqual(b.Buffer.Span.Slice(0, b.Size));
    }
    private static void CopySocketAddress(SocketAddress source, SocketAddress destination)
    {
        source.Buffer.Span.Slice(0, source.Size).CopyTo(destination.Buffer.Span);
        destination.Size = source.Size;
    }
    private static Socket CreateUdpSocket(IPAddress bindAddress, int port)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            // B3: Disable ICMP port-unreachable connection-reset errors on desktop sockets where supported.
            const int udpConnResetIoctl = -1744830452;
            try
            {
                socket.IOControl(udpConnResetIoctl, new byte[4], null);
            }
            catch (PlatformNotSupportedException)
            {
                // This optional socket behavior is unavailable on some runtimes; binding still works without it.
            }
            catch (SocketException)
            {
                // The OS may reject this optional control code; UDP transport remains usable with default behavior.
            }

            socket.Blocking = false;
            socket.Bind(new IPEndPoint(bindAddress, port));
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
    private static void ThrowIfBrowser()
    {
        if (OperatingSystem.IsBrowser())
        {
            throw new PlatformNotSupportedException("UdpNetTransport is not supported on browser-wasm.");
        }
    }
}
