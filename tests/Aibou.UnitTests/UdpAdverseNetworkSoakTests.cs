using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Aibou.Networking;
using Xunit;

namespace Aibou.UnitTests;

public sealed class UdpAdverseNetworkSoakTests
{
    [Fact]
    [Trait(TestCategory.Name, TestCategory.Network)]
    public void UdpAdverseNetworkSoak_LoopbackLossJitterReorderingAndReconnect()
    {
        byte[] key = Enumerable.Range(1, 32).Select(static n => (byte)n).ToArray();
        using var server = UdpNetTransport.CreateServer(
            IPAddress.Loopback,
            0,
            new UdpNetTransportOptions
            {
                EncryptionKey = key,
                MaxConnections = 2,
                TimeoutSeconds = 0.8,
                HeartbeatIntervalSeconds = 0.1,
            });
        using var proxy = new DeterministicUdpImpairmentProxy(new IPEndPoint(IPAddress.Loopback, server.LocalPort));
        using var firstClient = UdpNetTransport.CreateClient(
            IPAddress.Loopback,
            proxy.Port,
            new UdpNetTransportOptions
            {
                EncryptionKey = key,
                TimeoutSeconds = 0.8,
                HeartbeatIntervalSeconds = 0.1,
            });

        Assert.True(WaitUntil(() => firstClient.IsConnected && server.ActivePeerCount == 1, firstClient, server, proxy, TimeSpan.FromSeconds(4)));

        int serverPackets = 0;
        int clientPackets = 0;
        Span<byte> payload = stackalloc byte[4];
        for (int i = 0; i < 160; i++)
        {
            BitConverter.TryWriteBytes(payload, i);
            Assert.True(firstClient.TrySend(new NetConnectionId(1), NetChannelKind.Unreliable, payload));
            Assert.True(server.TrySend(new NetConnectionId(1), NetChannelKind.Unreliable, payload));
        }

        Assert.True(WaitForData(
            firstClient,
            server,
            proxy,
            ref serverPackets,
            ref clientPackets,
            TimeSpan.FromSeconds(3)));

        firstClient.Disconnect(new NetConnectionId(1));
        Assert.True(WaitUntil(
            () => server.ActivePeerCount == 0,
            firstClient,
            server,
            proxy,
            TimeSpan.FromSeconds(3)));

        using var reconnect = UdpNetTransport.CreateClient(
            IPAddress.Loopback,
            proxy.Port,
            new UdpNetTransportOptions
            {
                EncryptionKey = key,
                TimeoutSeconds = 0.8,
                HeartbeatIntervalSeconds = 0.1,
            });
        Assert.True(WaitUntil(
            () => reconnect.IsConnected && server.ActivePeerCount == 1,
            reconnect,
            server,
            proxy,
            TimeSpan.FromSeconds(4)));

        Assert.True(proxy.DroppedDatagrams > 0);
        Assert.True(proxy.ReorderedDatagrams > 0);
        Assert.True(serverPackets >= 20);
        Assert.True(clientPackets >= 20);
    }

    private static bool WaitUntil(
        Func<bool> condition,
        UdpNetTransport client,
        UdpNetTransport server,
        DeterministicUdpImpairmentProxy proxy,
        TimeSpan timeout)
    {
        long deadline = Stopwatch.GetTimestamp() + (long)(timeout.TotalSeconds * Stopwatch.Frequency);
        while (Stopwatch.GetTimestamp() < deadline)
        {
            DrainEvents(client);
            DrainEvents(server);
            proxy.Pump();
            if (condition())
            {
                return true;
            }

            Thread.Sleep(1);
        }

        return false;
    }

    private static void DrainEvents(UdpNetTransport transport)
    {
        while (transport.TryPollEvent(out NetTransportEvent ev))
        {
            if (ev.Kind == NetTransportEventKind.Data)
            {
                ev.Packet.Release();
            }
        }
    }

    private static void DrainData(UdpNetTransport transport, ref int count)
    {
        while (transport.TryPollEvent(out NetTransportEvent ev))
        {
            if (ev.Kind == NetTransportEventKind.Data)
            {
                count++;
                ev.Packet.Release();
            }
        }
    }

    private static bool WaitForData(
        UdpNetTransport client,
        UdpNetTransport server,
        DeterministicUdpImpairmentProxy proxy,
        ref int serverPackets,
        ref int clientPackets,
        TimeSpan timeout)
    {
        long deadline = Stopwatch.GetTimestamp() + (long)(timeout.TotalSeconds * Stopwatch.Frequency);
        while (Stopwatch.GetTimestamp() < deadline)
        {
            DrainData(server, ref serverPackets);
            DrainData(client, ref clientPackets);
            proxy.Pump();
            if (serverPackets >= 20 && clientPackets >= 20)
            {
                return true;
            }

            Thread.Sleep(1);
        }

        return false;
    }

    private sealed class DeterministicUdpImpairmentProxy : IDisposable
    {
        private readonly Socket _clientFacing = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        private readonly Socket _serverFacing = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        private readonly IPEndPoint _serverEndpoint;
        private readonly byte[] _receiveBuffer = new byte[65_535];
        private readonly PriorityQueue<ScheduledDatagram, (long DueTicks, int Order)> _pending = new();
        private IPEndPoint? _clientEndpoint;
        private long _sequence;
        private int _order;
        private long _lastDeliveredClientSequence;
        private long _lastDeliveredServerSequence;

        public DeterministicUdpImpairmentProxy(IPEndPoint serverEndpoint)
        {
            _serverEndpoint = serverEndpoint;
            _clientFacing.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            _serverFacing.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            Port = ((IPEndPoint)_clientFacing.LocalEndPoint!).Port;
        }

        public int Port { get; }
        public int DroppedDatagrams { get; private set; }
        public int ReorderedDatagrams { get; private set; }

        public void Pump()
        {
            QueueAvailable(_clientFacing, isClientToServer: true);
            QueueAvailable(_serverFacing, isClientToServer: false);

            long now = Stopwatch.GetTimestamp();
            while (_pending.TryPeek(out _, out (long DueTicks, int Order) priority) && priority.DueTicks <= now)
            {
                ScheduledDatagram datagram = _pending.Dequeue();
                if (datagram.IsClientToServer)
                {
                    if (datagram.Sequence < _lastDeliveredClientSequence)
                    {
                        ReorderedDatagrams++;
                    }

                    _lastDeliveredClientSequence = Math.Max(_lastDeliveredClientSequence, datagram.Sequence);
                }
                else
                {
                    if (datagram.Sequence < _lastDeliveredServerSequence)
                    {
                        ReorderedDatagrams++;
                    }

                    _lastDeliveredServerSequence = Math.Max(_lastDeliveredServerSequence, datagram.Sequence);
                }

                datagram.Egress.SendTo(datagram.Payload, SocketFlags.None, datagram.Target);
            }
        }

        private void QueueAvailable(Socket ingress, bool isClientToServer)
        {
            while (ingress.Available > 0)
            {
                EndPoint source = new IPEndPoint(IPAddress.Any, 0);
                int length = ingress.ReceiveFrom(_receiveBuffer, SocketFlags.None, ref source);
                long sequence = ++_sequence;
                if (sequence % 17 == 6)
                {
                    DroppedDatagrams++;
                    continue;
                }

                if (isClientToServer)
                {
                    _clientEndpoint = (IPEndPoint)source;
                }

                IPEndPoint? destination = isClientToServer ? _serverEndpoint : _clientEndpoint;
                if (destination is null)
                {
                    continue;
                }

                int delayMilliseconds = (int)(sequence % 7) switch
                {
                    0 => 14,
                    1 => 0,
                    2 => 8,
                    3 => 1,
                    4 => 10,
                    5 => 2,
                    _ => 5,
                };
                byte[] copy = _receiveBuffer.AsSpan(0, length).ToArray();
                long due = Stopwatch.GetTimestamp() + delayMilliseconds * Stopwatch.Frequency / 1000;
                Socket egress = isClientToServer ? _serverFacing : _clientFacing;
                _pending.Enqueue(
                    new ScheduledDatagram(copy, destination, egress, isClientToServer, sequence),
                    (due, _order++));
            }
        }

        public void Dispose()
        {
            _clientFacing.Dispose();
            _serverFacing.Dispose();
        }

        private sealed record ScheduledDatagram(
            byte[] Payload,
            IPEndPoint Target,
            Socket Egress,
            bool IsClientToServer,
            long Sequence);
    }
}
