using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using Aibou.Networking;

namespace Aibou.Benchmarks;

internal static class UdpSoakRunner
{
    private const int Sessions = 2;
    private const int Packets = 1000;
    private const int IntervalMs = 20;
    private const int DrainMs = 2000;
    private const int MinimumReplies = Packets * 9 / 10;
    private const int PayloadSize = sizeof(int) * 2;
    private const string KeyVariable = "AIBOU_UDP_SOAK_KEY";

    internal static void Run(string[] args)
    {
        if (args.Length != 4 || args[1] is not ("server" or "client") ||
            !IPAddress.TryParse(args[2], out var address) || !ushort.TryParse(args[3], out ushort port) || port == 0)
        {
            throw new ArgumentException("Usage: --udp-soak <server|client> <bind-or-remote-IP> <port>");
        }

        var key = Convert.FromBase64String(Environment.GetEnvironmentVariable(KeyVariable)
            ?? throw new InvalidOperationException($"Set {KeyVariable} to a shared base64-encoded 32-byte test key."));
        try
        {
            var options = new UdpNetTransportOptions { EncryptionKey = key, MaxConnections = Sessions };
            if (args[1] == "server")
            {
                using var server = UdpNetTransport.CreateServer(address, port, options);
                Serve(server);
                return;
            }
            for (int round = 0; round < Sessions; round++)
            {
                using var client = UdpNetTransport.CreateClient(address, port, options);
                Measure(client, round);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static void Serve(UdpNetTransport server)
    {
        Console.WriteLine($"Encrypted UDP soak ready on port {server.LocalPort}.");
        var clock = Stopwatch.StartNew();
        var seen = new HashSet<int>();
        while (clock.Elapsed < TimeSpan.FromMinutes(10))
        {
            while (server.TryPollEvent(out var ev))
            {
                if (ev.Kind != NetTransportEventKind.Data)
                {
                    continue;
                }
                try
                {
                    var payload = ev.Packet.Payload;
                    if (payload.Length == PayloadSize &&
                        BinaryPrimitives.ReadInt32LittleEndian(payload) is >= 0 and < Sessions and var round &&
                        BinaryPrimitives.ReadInt32LittleEndian(payload[sizeof(int)..]) is >= 0 and < Packets)
                    {
                        seen.Add(round);
                        server.TrySend(ev.ConnectionId, NetChannelKind.Unreliable, payload);
                    }
                }
                finally
                {
                    ev.Packet.Release();
                }
            }
            if (seen.Count == Sessions && server.ActivePeerCount == 0)
            {
                return;
            }
            Thread.Sleep(1);
        }
        throw new TimeoutException("No completed UDP soak within ten minutes.");
    }

    private static void Measure(UdpNetTransport client, int round)
    {
        var clock = Stopwatch.StartNew();
        var sentAt = new long[Packets];
        var rtts = new List<double>(Packets);
        Span<byte> payload = stackalloc byte[PayloadSize];
        BinaryPrimitives.WriteInt32LittleEndian(payload, round);
        int sent = 0;
        long nextSend = 0;
        NetConnectionId server = default;
        while (clock.Elapsed < TimeSpan.FromSeconds(60))
        {
            while (client.TryPollEvent(out var ev))
            {
                if (ev.Kind == NetTransportEventKind.Connected)
                {
                    server = ev.ConnectionId;
                }
                else if (ev.Kind == NetTransportEventKind.Disconnected)
                {
                    throw new IOException("Lost the UDP session during measurement.");
                }
                else if (ev.Kind == NetTransportEventKind.Data)
                {
                    try
                    {
                        var reply = ev.Packet.Payload;
                        if (reply.Length != PayloadSize || BinaryPrimitives.ReadInt32LittleEndian(reply) != round)
                        {
                            throw new InvalidDataException("Unexpected UDP soak response.");
                        }
                        int seq = BinaryPrimitives.ReadInt32LittleEndian(reply[sizeof(int)..]);
                        if ((uint)seq < (uint)sent && sentAt[seq] != 0)
                        {
                            rtts.Add(Stopwatch.GetElapsedTime(sentAt[seq]).TotalMilliseconds);
                            sentAt[seq] = 0;
                        }
                    }
                    finally
                    {
                        ev.Packet.Release();
                    }
                }
            }
            if (server.IsValid && sent < Packets && clock.ElapsedMilliseconds >= nextSend)
            {
                BinaryPrimitives.WriteInt32LittleEndian(payload[sizeof(int)..], sent);
                sentAt[sent] = Stopwatch.GetTimestamp();
                if (!client.TrySend(server, NetChannelKind.Unreliable, payload))
                {
                    throw new IOException("Failed to send UDP soak sample.");
                }
                sent++;
                nextSend = clock.ElapsedMilliseconds + IntervalMs;
            }
            if (sent == Packets && (rtts.Count == Packets || clock.ElapsedMilliseconds >= nextSend + DrainMs))
            {
                client.Disconnect(server);
                rtts.Sort();
                Console.WriteLine($"Session {round + 1}: {rtts.Count}/{Packets} replies.");
                if (rtts.Count < MinimumReplies)
                {
                    throw new IOException($"UDP soak requires at least {MinimumReplies} unique replies per session.");
                }
                double Percentile(double p) => rtts[(int)Math.Ceiling(p * rtts.Count) - 1];
                Console.WriteLine($"RTT ms: p50 {Percentile(.50):F2}, p95 {Percentile(.95):F2}, p99 {Percentile(.99):F2}");
                return;
            }
            Thread.Sleep(1);
        }
        throw new TimeoutException("UDP soak session did not finish within a minute.");
    }
}
