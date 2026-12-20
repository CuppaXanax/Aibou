using System.Net;
using System.Net.Sockets;
using Aibou.Networking;
using Xunit;

namespace Aibou.UnitTests;

public sealed class UdpTransportSecurityDefaultsTests
{
    [Fact]
    public void MissingEncryptionKey_IsRejectedUnlessLoopbackPlaintextIsExplicitlyEnabled()
    {
        Assert.Contains(
            "EncryptionKey",
            Assert.Throws<ArgumentException>(() =>
                UdpNetTransport.CreateServer(IPAddress.Loopback, 0, new UdpNetTransportOptions())).Message);
        Assert.Contains(
            "exactly 32 bytes",
            Assert.Throws<ArgumentException>(() =>
                UdpNetTransport.CreateServer(
                    IPAddress.Loopback,
                    0,
                    new UdpNetTransportOptions { EncryptionKey = new byte[31] })).Message);
        Assert.Contains(
            "EncryptionKey",
            Assert.Throws<InvalidOperationException>(() =>
                UdpNetTransport.CreateServer(IPAddress.Loopback, 0)).Message);

        using var server = UdpNetTransport.CreateServer(
            IPAddress.Loopback,
            0,
            new UdpNetTransportOptions { AllowInsecureForLocalTesting = true });
        Assert.False(server.IsEncrypted);

        Assert.Throws<ArgumentException>(() =>
            UdpNetTransport.CreateServer(
                IPAddress.Any,
                0,
                new UdpNetTransportOptions { AllowInsecureForLocalTesting = true }));
        Assert.Throws<ArgumentException>(() =>
            UdpNetTransport.CreateClient(
                IPAddress.Parse("192.0.2.1"),
                9000,
                new UdpNetTransportOptions { AllowInsecureForLocalTesting = true }));
    }

    [Fact]
    public void DualStackServer_KeepsIpv4MappedAndIpv6EndpointsAsDistinctPeers()
    {
        if (!Socket.OSSupportsIPv6)
        {
            var options = new UdpNetTransportOptions { EncryptionKey = new byte[32] };
            Assert.Throws<PlatformNotSupportedException>(() =>
                UdpNetTransport.CreateClient(IPAddress.IPv6Loopback, 9000, options));
            Assert.Throws<PlatformNotSupportedException>(() =>
                UdpNetTransport.CreateServer(IPAddress.IPv6Any, 0, options));
            return;
        }

        byte[] key = Enumerable.Range(0, 32).Select(static n => (byte)n).ToArray();
        using var server = UdpNetTransport.CreateServer(
            IPAddress.Any,
            0,
            new UdpNetTransportOptions { EncryptionKey = key, MaxConnections = 2 });
        using var ipv4Client = UdpNetTransport.CreateClient(
            IPAddress.Loopback,
            server.LocalPort,
            new UdpNetTransportOptions { EncryptionKey = key });
        using var ipv6Client = UdpNetTransport.CreateClient(
            IPAddress.IPv6Loopback,
            server.LocalPort,
            new UdpNetTransportOptions { EncryptionKey = key });

        for (int i = 0; i < 500 && (server.ActivePeerCount != 2 || !ipv4Client.IsConnected || !ipv6Client.IsConnected); i++)
        {
            _ = server.TryPollEvent(out _);
            _ = ipv4Client.TryPollEvent(out _);
            _ = ipv6Client.TryPollEvent(out _);
            Thread.Sleep(2);
        }

        Assert.True(ipv4Client.IsConnected);
        Assert.True(ipv6Client.IsConnected);
        Assert.Equal(2, server.ActivePeerCount);
    }
}
