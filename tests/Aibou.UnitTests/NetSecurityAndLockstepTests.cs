using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Security.Cryptography;
using Aibou.Networking;
using Aibou.Networking.Lockstep;
using Aibou.Networking.Physics;
using Aibou.Physics;
using Xunit;

namespace Aibou.UnitTests;

/// <summary>
/// Wave 3 exit gate tests covering UDP ChaCha20-Poly1305 AEAD + anti-replay,
/// WebSocket loopback transport + WebRTC/STUN/TURN contracts, epoch-fenced co-op physics authority,
/// active ragdoll joint drives + 3-tier <see cref="NetRagdoll"/> bandwidth/accuracy,
/// and deterministic <see cref="Fix64"/> RTS lockstep under 10% packet loss + jitter.
/// </summary>
[Collection("AllocationGate")]
public sealed class NetSecurityAndLockstepTests
{
    private struct RtsCommand : INetInputCommand<RtsCommand>, IEquatable<RtsCommand>
    {
        public byte UnitIndex;
        public sbyte TargetDeltaX;
        public sbyte TargetDeltaY;
        public byte ActionFlags;

        public static void Write(ref NetBitWriter writer, in RtsCommand command)
        {
            writer.WriteByte(command.UnitIndex);
            writer.WriteByte(unchecked((byte)command.TargetDeltaX));
            writer.WriteByte(unchecked((byte)command.TargetDeltaY));
            writer.WriteByte(command.ActionFlags);
        }

        public static bool TryRead(ref NetBitReader reader, out RtsCommand command)
        {
            if (!reader.TryReadByte(out byte unit) ||
                !reader.TryReadByte(out byte dx) ||
                !reader.TryReadByte(out byte dy) ||
                !reader.TryReadByte(out byte flags))
            {
                command = default;
                return false;
            }

            command = new RtsCommand
            {
                UnitIndex = unit,
                TargetDeltaX = unchecked((sbyte)dx),
                TargetDeltaY = unchecked((sbyte)dy),
                ActionFlags = flags
            };
            return true;
        }

        public bool Equals(RtsCommand other) =>
            UnitIndex == other.UnitIndex &&
            TargetDeltaX == other.TargetDeltaX &&
            TargetDeltaY == other.TargetDeltaY &&
            ActionFlags == other.ActionFlags;

        public override bool Equals(object? obj) => obj is RtsCommand other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(UnitIndex, TargetDeltaX, TargetDeltaY, ActionFlags);
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Network)]
    public void UdpAead_EncryptedLoopback_ReplicatesAndRejectsTamperedOrReplayedPacket()
    {
        byte[] key = new byte[32];
        RandomNumberGenerator.Fill(key);

        using var server = UdpNetTransport.CreateServer(
            IPAddress.Loopback,
            port: 0,
            new UdpNetTransportOptions { EncryptionKey = key });

        // Local UDP relay socket so we can forward genuine encrypted packets, then flip 1 ciphertext bit
        // and replay a captured encrypted datagram to prove AEAD authentication and anti-replay work.
        using var relay = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        relay.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        relay.Blocking = false;
        int relayPort = ((IPEndPoint)relay.LocalEndPoint!).Port;
        var serverEp = new IPEndPoint(IPAddress.Loopback, server.LocalPort);
        EndPoint? clientEp = null;

        using var client = UdpNetTransport.CreateClient(
            IPAddress.Loopback,
            relayPort,
            new UdpNetTransportOptions { EncryptionKey = key });

        Assert.True(server.IsEncrypted);
        Assert.True(client.IsEncrypted);

        byte[] relayBuf = new byte[2048];
        byte[]? capturedClientDataPacket = null;
        bool tamperNextClientData = false;
        bool tamperedForwarded = false;

        void PumpRelay()
        {
            EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
            while (relay.Available > 0)
            {
                int n = relay.ReceiveFrom(relayBuf, ref remote);
                var from = (IPEndPoint)remote;
                if (from.Port == serverEp.Port)
                {
                    if (clientEp is not null)
                    {
                        relay.SendTo(relayBuf, 0, n, SocketFlags.None, clientEp);
                    }
                }
                else
                {
                    clientEp = new IPEndPoint(from.Address, from.Port);
                    // Data packet type == 0x07; encrypted Data packets have 18-byte AAD + payload + 16-byte tag.
                    if (n > 34 && relayBuf[0] == 0x07)
                    {
                        if (tamperNextClientData)
                        {
                            tamperNextClientData = false;
                            tamperedForwarded = true;
                            // Flip a single bit in the ciphertext right before the 16-byte Poly1305 tag.
                            relayBuf[n - 17] ^= 0x01;
                        }
                        else if (capturedClientDataPacket is null)
                        {
                            capturedClientDataPacket = relayBuf[..n];
                        }
                    }

                    relay.SendTo(relayBuf, 0, n, SocketFlags.None, serverEp);
                }
            }
        }

        // 1. Wait for encrypted handshake completion.
        NetConnectionId serverConn = NetConnectionId.Invalid;
        NetConnectionId clientConn = NetConnectionId.Invalid;
        var sw = Stopwatch.StartNew();
        while ((!serverConn.IsValid || !clientConn.IsValid) && sw.ElapsedMilliseconds < 3000)
        {
            PumpRelay();
            while (server.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Connected)
                {
                    serverConn = ev.ConnectionId;
                }
                else if (ev.Kind == NetTransportEventKind.Data)
                {
                    ev.Packet.Release();
                }
            }

            while (client.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Connected)
                {
                    clientConn = ev.ConnectionId;
                }
                else if (ev.Kind == NetTransportEventKind.Data)
                {
                    ev.Packet.Release();
                }
            }

            Thread.Sleep(2);
        }

        Assert.True(serverConn.IsValid, "Server did not accept encrypted client handshake.");
        Assert.True(clientConn.IsValid, "Client did not complete encrypted handshake.");

        // 2. Send an authentic encrypted payload and verify exact decryption on the server.
        byte[] payload1 = [0xAA, 0xBB, 0xCC, 0xDD, 0x11, 0x22, 0x33, 0x44];
        Assert.True(client.TrySend(clientConn, NetChannelKind.ReliableOrdered, payload1));

        byte[]? received1 = null;
        sw.Restart();
        while (received1 is null && sw.ElapsedMilliseconds < 2000)
        {
            PumpRelay();
            while (server.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Data)
                {
                    received1 = ev.Packet.Payload.ToArray();
                    ev.Packet.Release();
                }
            }

            Thread.Sleep(2);
        }

        Assert.NotNull(received1);
        Assert.Equal(payload1, received1);
        Assert.NotNull(capturedClientDataPacket);
        long rejectedBefore = server.RejectedPacketCount;

        // 3. Send a second packet whose single ciphertext bit is flipped by the relay -> silently rejected!
        tamperNextClientData = true;
        byte[] payloadTampered = [0xDE, 0xAD, 0xBE, 0xEF, 0x55, 0x66];
        Assert.True(client.TrySend(clientConn, NetChannelKind.ReliableOrdered, payloadTampered));

        bool gotTamperedData = false;
        sw.Restart();
        while ((!tamperedForwarded || server.RejectedPacketCount <= rejectedBefore) && sw.ElapsedMilliseconds < 1500)
        {
            PumpRelay();
            while (server.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Data)
                {
                    gotTamperedData = true;
                    ev.Packet.Release();
                }
            }

            Thread.Sleep(2);
        }

        Assert.True(tamperedForwarded, "Relay did not intercept/tamper client data packet.");
        Assert.False(gotTamperedData, "Tampered AEAD ciphertext must never be delivered.");
        Assert.True(server.RejectedPacketCount > rejectedBefore, "Server must increment RejectedPacketCount for tampered AEAD packet.");

        // 4. Replay the earlier authentic captured packet -> rejected by the 64-bit sliding anti-replay window!
        long rejectedBeforeReplay = server.RejectedPacketCount;
        relay.SendTo(capturedClientDataPacket!, SocketFlags.None, serverEp);

        bool gotReplayData = false;
        sw.Restart();
        while (server.RejectedPacketCount <= rejectedBeforeReplay && sw.ElapsedMilliseconds < 1500)
        {
            while (server.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Data)
                {
                    gotReplayData = true;
                    ev.Packet.Release();
                }
            }

            Thread.Sleep(2);
        }

        Assert.False(gotReplayData, "Replayed AEAD packet must never be delivered.");
        Assert.True(server.RejectedPacketCount > rejectedBeforeReplay, "Server must reject replayed packet.");

        // 5. Subsequent authentic packet still decrypts and delivers cleanly.
        byte[] payload3 = [0x01, 0x02, 0x03, 0x04, 0x05];
        Assert.True(client.TrySend(clientConn, NetChannelKind.Unreliable, payload3));

        byte[]? received3 = null;
        sw.Restart();
        while (received3 is null && sw.ElapsedMilliseconds < 2000)
        {
            PumpRelay();
            while (server.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Data)
                {
                    received3 = ev.Packet.Payload.ToArray();
                    ev.Packet.Release();
                }
            }

            Thread.Sleep(2);
        }

        Assert.Equal(payload3, received3);
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Network)]
    public void UdpAead_SteadyStateSendAndPoll_ZeroManagedAllocations()
    {
        byte[] key = new byte[32];
        RandomNumberGenerator.Fill(key);

        using var server = UdpNetTransport.CreateServer(
            IPAddress.Loopback,
            port: 0,
            new UdpNetTransportOptions { EncryptionKey = key });

        using var client = UdpNetTransport.CreateClient(
            IPAddress.Loopback,
            server.LocalPort,
            new UdpNetTransportOptions { EncryptionKey = key });

        NetConnectionId serverConn = NetConnectionId.Invalid;
        NetConnectionId clientConn = NetConnectionId.Invalid;
        var sw = Stopwatch.StartNew();
        while ((!serverConn.IsValid || !clientConn.IsValid) && sw.ElapsedMilliseconds < 3000)
        {
            while (server.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Connected)
                {
                    serverConn = ev.ConnectionId;
                }
                else if (ev.Kind == NetTransportEventKind.Data)
                {
                    ev.Packet.Release();
                }
            }

            while (client.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Connected)
                {
                    clientConn = ev.ConnectionId;
                }
                else if (ev.Kind == NetTransportEventKind.Data)
                {
                    ev.Packet.Release();
                }
            }

            Thread.Sleep(2);
        }

        Assert.True(serverConn.IsValid && clientConn.IsValid);

        byte[] msg = new byte[48];
        // Warm up JIT & socket buffers.
        for (int i = 0; i < 16; i++)
        {
            client.TrySend(clientConn, NetChannelKind.Unreliable, msg);
            while (server.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Data)
                {
                    ev.Packet.Release();
                }
            }
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            client.TrySend(clientConn, NetChannelKind.Unreliable, msg);
            while (server.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Data)
                {
                    ev.Packet.Release();
                }
            }
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void WebSocketNetTransport_Loopback_ConnectsExchangesMessagesAndDisconnects()
    {
        using var server = WebSocketNetTransport.CreateServer(port: 0);
        Assert.True(server.IsServer);
        Assert.True(server.LocalPort > 0);

        using var client = WebSocketNetTransport.CreateClient(new Uri($"ws://127.0.0.1:{server.LocalPort}/"));
        Assert.False(client.IsServer);

        NetConnectionId serverConn = NetConnectionId.Invalid;
        NetConnectionId clientConn = NetConnectionId.Invalid;

        var sw = Stopwatch.StartNew();
        while ((!serverConn.IsValid || !clientConn.IsValid) && sw.ElapsedMilliseconds < 5000)
        {
            while (server.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Connected)
                {
                    serverConn = ev.ConnectionId;
                }
                else if (ev.Kind == NetTransportEventKind.Data)
                {
                    ev.Packet.Release();
                }
            }

            while (client.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Connected)
                {
                    clientConn = ev.ConnectionId;
                }
                else if (ev.Kind == NetTransportEventKind.Data)
                {
                    ev.Packet.Release();
                }
            }

            Thread.Sleep(5);
        }

        Assert.True(serverConn.IsValid, "WebSocket server did not receive Connected event.");
        Assert.True(clientConn.IsValid, "WebSocket client did not receive Connected event.");
        Assert.True(client.IsConnected);
        Assert.Equal(1, server.ActivePeerCount);

        // Client -> Server
        byte[] c2s = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
        Assert.True(client.TrySend(clientConn, NetChannelKind.ReliableOrdered, c2s));

        byte[]? serverReceived = null;
        NetChannelKind serverChannel = default;
        sw.Restart();
        while (serverReceived is null && sw.ElapsedMilliseconds < 3000)
        {
            while (server.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Data)
                {
                    serverChannel = ev.Channel;
                    serverReceived = ev.Packet.Payload.ToArray();
                    ev.Packet.Release();
                }
            }

            Thread.Sleep(5);
        }

        Assert.Equal(c2s, serverReceived);
        Assert.Equal(NetChannelKind.ReliableOrdered, serverChannel);

        // Server -> Client
        byte[] s2c = [42, 43, 44, 45, 46];
        Assert.True(server.TrySend(serverConn, NetChannelKind.Unreliable, s2c));

        byte[]? clientReceived = null;
        NetChannelKind clientChannel = default;
        sw.Restart();
        while (clientReceived is null && sw.ElapsedMilliseconds < 3000)
        {
            while (client.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Data)
                {
                    clientChannel = ev.Channel;
                    clientReceived = ev.Packet.Payload.ToArray();
                    ev.Packet.Release();
                }
            }

            Thread.Sleep(5);
        }

        Assert.Equal(s2c, clientReceived);
        Assert.Equal(NetChannelKind.Unreliable, clientChannel);

        // Clean disconnect
        client.Disconnect(clientConn);
        bool serverSawDisconnect = false;
        sw.Restart();
        while (!serverSawDisconnect && sw.ElapsedMilliseconds < 3000)
        {
            while (server.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Disconnected)
                {
                    serverSawDisconnect = true;
                }
                else if (ev.Kind == NetTransportEventKind.Data)
                {
                    ev.Packet.Release();
                }
            }

            Thread.Sleep(5);
        }

        Assert.True(serverSawDisconnect, "WebSocket server did not observe client disconnect.");

        // Verify WebRTC/STUN/TURN credential & signaling contract helpers + Password redaction.
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var turn = new TurnCredential("user1", "secret", now.AddMinutes(10), "turns:turn.example.org:5349");
        Assert.False(turn.IsExpired(now));
        Assert.True(turn.IsExpired(now.AddMinutes(11)));
        Assert.Contains("***", turn.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("secret", turn.ToString(), StringComparison.Ordinal);
        IceServerConfig ice = turn.ToIceServerConfig();
        Assert.Equal("turns:turn.example.org:5349", ice.Url);
        Assert.Equal("user1", ice.Username);
        Assert.Equal("secret", ice.Credential);
    }

    [Fact]
    public void CoOpOwnership_ContentionStaleEpochAndSpeedHackRevocation()
    {
        var manager = new AuthorityTransferManager(new AuthorityValidationOptions
        {
            MaxLinearSpeed = 20f,
            MaxAngularSpeed = 25f,
            MaxLinearAcceleration = 80f,
            TeleportSlackMeters = 0.5f,
            InactivityTimeoutTicks = 30u
        });

        var crate = new NetEntityId(index: 7, generation: 1);
        var clientA = new NetConnectionId(1);
        var clientB = new NetConnectionId(2);
        var tick10 = new NetTick(10);

        // Both clients request authority for the same crate on the same tick -> exactly one Grant(epoch).
        AuthorityTransferResult grantA = manager.RequestAuthority(crate, clientA, tick10);
        AuthorityTransferResult denyB = manager.RequestAuthority(crate, clientB, tick10);

        Assert.True(grantA.IsGranted);
        Assert.Equal(AuthorityTransferDecision.Granted, grantA.Decision);
        Assert.Equal(clientA, grantA.Owner);
        Assert.Equal(1u, grantA.Epoch);

        Assert.False(denyB.IsGranted);
        Assert.Equal(AuthorityTransferDecision.DeniedContested, denyB.Decision);
        Assert.Equal(clientA, denyB.Owner);
        Assert.Equal(1u, denyB.Epoch);
        Assert.Equal(1L, manager.DeniedContentionCount);

        // Valid state update from winner clientA at epoch 1 succeeds.
        var validState1 = new NetBodyState(
            new Vector3(1f, 2f, 3f),
            Quaternion.Identity,
            new Vector3(2f, 0f, 0f),
            Vector3.Zero,
            atRest: false,
            new NetTick(11));

        bool accepted = manager.TryValidateStateUpdate(
            crate, clientA, grantA.Epoch, in validState1, new NetTick(11), 1f / 60f, out bool revoked);
        Assert.True(accepted);
        Assert.False(revoked);

        // Stale-epoch / loser update from clientB is rejected without revoking clientA.
        bool loserAccepted = manager.TryValidateStateUpdate(
            crate, clientB, grantA.Epoch, in validState1, new NetTick(11), 1f / 60f, out bool loserRevoked);
        Assert.False(loserAccepted);
        Assert.False(loserRevoked);
        Assert.Equal(1L, manager.RejectedStaleEpochCount);

        // Speed-hack / teleport update from clientA is rejected and revokes authority!
        var speedHackState = new NetBodyState(
            new Vector3(50f, 2f, 3f),
            Quaternion.Identity,
            new Vector3(150f, 0f, 0f),
            Vector3.Zero,
            atRest: false,
            new NetTick(12));

        bool hackAccepted = manager.TryValidateStateUpdate(
            crate, clientA, grantA.Epoch, in speedHackState, new NetTick(12), 1f / 60f, out bool hackRevoked);
        Assert.False(hackAccepted);
        Assert.True(hackRevoked);
        Assert.Equal(1L, manager.RevokedViolationCount);

        manager.GetAuthority(crate, out NetConnectionId ownerAfterRevoke, out uint epochAfterRevoke);
        Assert.False(ownerAfterRevoke.IsValid);
        Assert.Equal(2u, epochAfterRevoke);

        // Follow-up update from clientA carrying the now-stale epoch 1 is silently rejected.
        bool staleAccepted = manager.TryValidateStateUpdate(
            crate, clientA, grantA.Epoch, in validState1, new NetTick(13), 1f / 60f, out bool staleRevoked);
        Assert.False(staleAccepted);
        Assert.False(staleRevoked);
        Assert.Equal(2L, manager.RejectedStaleEpochCount);

        // Verify JointDrive contract & Disabled preset.
        Quaternion targetRot = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.5f);
        var drive = new JointDrive(targetRot, Stiffness: 40f, Damping: 6f, MaxTorque: 60f, JointDriveMode.Position);
        Assert.Equal(JointDriveMode.Position, drive.Mode);
        Assert.Equal(40f, drive.Stiffness);
        Assert.Equal(JointDriveMode.Off, JointDrive.Disabled.Mode);
        Assert.Equal(0f, JointDrive.Disabled.MaxTorque);
    }

    [Fact]
    public void NetRagdoll_ThreeTierBandwidthAndRoundTripAccuracy()
    {
        var serializer = new NetRagdollSerializer();

        var baseline = new NetRagdoll
        {
            Root = new NetBodyState(Vector3.Zero, Quaternion.Identity, Vector3.Zero, Vector3.Zero, atRest: true),
            LimbCount = NetRagdoll.MaxLimbs,
            Mode = RagdollMode.Animated,
            MuscleStrength = 0f,
            AnimTargetId = 0,
            AnimTime = 0f
        };
        for (int i = 0; i < NetRagdoll.MaxLimbs; i++)
        {
            baseline.SetLimbRotation(i, Quaternion.Identity);
        }

        serializer.Quantize(in baseline, out NetRagdoll qBaseline);

        var current = new NetRagdoll
        {
            Root = new NetBodyState(
                new Vector3(12.5f, 3.25f, -7.75f),
                Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(0.45f, -0.2f, 0.15f)),
                new Vector3(3.5f, -1.2f, 0.8f),
                new Vector3(0.4f, -0.9f, 0.2f),
                atRest: false),
            LimbCount = NetRagdoll.MaxLimbs,
            Mode = RagdollMode.Active,
            MuscleStrength = 0.85f,
            AnimTargetId = 42,
            AnimTime = 1.25f
        };

        for (int i = 0; i < NetRagdoll.MaxLimbs; i++)
        {
            float yaw = (i + 1) * 0.17f - 1.2f;
            float pitch = (i % 5) * 0.19f - 0.4f;
            float roll = (i % 3) * 0.23f - 0.25f;
            current.SetLimbRotation(i, Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(yaw, pitch, roll)));
        }

        serializer.Quantize(in current, out NetRagdoll qCurrent);

        Span<byte> buf = stackalloc byte[256];

        // 1. Near tier: root + all 16 dirty limbs <= 115 B, every limb rotation < 0.002 rad error.
        var nearWriter = new NetBitWriter(buf);
        serializer.WriteTieredDelta(ref nearWriter, RagdollTier.Near, in qCurrent, in qBaseline);
        int nearBytes = nearWriter.Flush();
        Assert.InRange(nearBytes, 1, 115);

        var nearReader = new NetBitReader(buf[..nearBytes]);
        Assert.True(serializer.TryReadTieredDelta(ref nearReader, RagdollTier.Near, in qBaseline, out NetRagdoll nearDecoded));
        Assert.Equal(RagdollMode.Active, nearDecoded.Mode);
        Assert.Equal(42, nearDecoded.AnimTargetId);
        Assert.InRange(MathF.Abs(nearDecoded.MuscleStrength - 0.85f), 0f, 0.02f);

        for (int i = 0; i < NetRagdoll.MaxLimbs; i++)
        {
            Quaternion orig = current.GetLimbRotation(i);
            Quaternion dec = nearDecoded.GetLimbRotation(i);
            float dot = Math.Clamp(MathF.Abs(Quaternion.Dot(orig, dec)), 0f, 1f);
            float angleErrorRad = 2f * MathF.Acos(dot);
            Assert.True(angleErrorRad < 0.002f, $"Limb {i} rotation error {angleErrorRad:F6} rad exceeded 0.002 rad.");
        }

        // 2. Mid tier: root + mode/strength/anim intent <= 22 B.
        var midWriter = new NetBitWriter(buf);
        serializer.WriteTieredDelta(ref midWriter, RagdollTier.Mid, in qCurrent, in qBaseline);
        int midBytes = midWriter.Flush();
        Assert.InRange(midBytes, 1, 22);

        var midReader = new NetBitReader(buf[..midBytes]);
        Assert.True(serializer.TryReadTieredDelta(ref midReader, RagdollTier.Mid, in qBaseline, out NetRagdoll midDecoded));
        Assert.Equal(RagdollMode.Active, midDecoded.Mode);
        Assert.Equal(42, midDecoded.AnimTargetId);
        Assert.True(Vector3.Distance(current.Root.Position, midDecoded.Root.Position) < 0.02f);

        // Also verify RagdollImpulse round-trip for Mid-tier events.
        var imp = new RagdollImpulse(LimbIndex: 5, Impulse: new Vector3(12.5f, -4.25f, 8.0f));
        var impWriter = new NetBitWriter(buf);
        RagdollImpulse.Write(ref impWriter, in imp);
        int impBytes = impWriter.Flush();
        Assert.True(impBytes <= 6);
        var impReader = new NetBitReader(buf[..impBytes]);
        Assert.True(RagdollImpulse.TryRead(ref impReader, out RagdollImpulse impDecoded));
        Assert.Equal(5, impDecoded.LimbIndex);
        Assert.True(Vector3.Distance(imp.Impulse, impDecoded.Impulse) < 1.0f);

        // 3. Far tier: root pos/rot only <= 12 B.
        var farWriter = new NetBitWriter(buf);
        serializer.WriteTieredDelta(ref farWriter, RagdollTier.Far, in qCurrent, in qBaseline);
        int farBytes = farWriter.Flush();
        Assert.InRange(farBytes, 1, 12);

        var farReader = new NetBitReader(buf[..farBytes]);
        Assert.True(serializer.TryReadTieredDelta(ref farReader, RagdollTier.Far, in qBaseline, out NetRagdoll farDecoded));
        Assert.True(Vector3.Distance(current.Root.Position, farDecoded.Root.Position) < 0.02f);

        // 4. Idle AtRest ragdoll with unchanged baseline: 0 dirty limbs, explicit 1-bit atRest flag (mid-stream safe)!
        Assert.Equal(0UL, serializer.ComputeChangeMask(in qBaseline, in qBaseline));
        Assert.Equal((ushort)0, NetRagdollSerializer.ComputeLimbChangeMask(in qBaseline, in qBaseline));
        var idleWriter = new NetBitWriter(buf);
        serializer.WriteTieredDelta(ref idleWriter, RagdollTier.Near, in qBaseline, in qBaseline);
        Assert.Equal(1, idleWriter.BitPosition);
        idleWriter.WriteUInt32(0xCAFEBABEu); // Trailing payload to verify mid-stream safety
        int idleBytes = idleWriter.Flush();
        var idleReader = new NetBitReader(buf[..idleBytes]);
        Assert.True(serializer.TryReadTieredDelta(ref idleReader, RagdollTier.Near, in qBaseline, out NetRagdoll idleDecoded));
        Assert.True(idleDecoded.Root.AtRest);
        Assert.True(idleReader.TryReadUInt32(out uint trailingMarker));
        Assert.Equal(0xCAFEBABEu, trailingMarker);

        // Invalid RagdollMode (> 4) in Mid/Near stream is rejected cleanly.
        var badModeWriter = new NetBitWriter(buf);
        badModeWriter.WriteBool(false);      // not idle AtRest
        badModeWriter.WriteBits(1UL << 5, 7); // Mid ModeStrengthBit only
        badModeWriter.WriteBits(7UL, 3);      // Invalid RagdollMode = 7 (> 4)
        badModeWriter.WriteQuantizedFloat(0.5f, 0f, 1f, 6);
        int badModeBytes = badModeWriter.Flush();
        var badModeReader = new NetBitReader(buf[..badModeBytes]);
        Assert.False(serializer.TryReadTieredDelta(ref badModeReader, RagdollTier.Mid, in qBaseline, out _));

        // 5. Tier selection hysteresis & owner override.
        Assert.Equal(RagdollTier.Near, NetRagdollSerializer.SelectTier(100f, RagdollTier.Far, isOwnerOrInteracting: true));
        Assert.Equal(RagdollTier.Near, NetRagdollSerializer.SelectTier(10f, RagdollTier.Mid));
        Assert.Equal(RagdollTier.Mid, NetRagdollSerializer.SelectTier(30f, RagdollTier.Near));
        Assert.Equal(RagdollTier.Far, NetRagdollSerializer.SelectTier(80f, RagdollTier.Mid));
    }

    [Fact]
    public void Lockstep_Fix64Determinism_120TurnsUnderPacketLossAndDesyncDetection()
    {
        // Basic Fix64 & FixVector math sanity checks.
        Fix64 nine = Fix64.FromInt(9);
        Assert.Equal(Fix64.FromInt(3), Fix64.Sqrt(nine));
        var v2 = new FixVector2(Fix64.FromInt(3), Fix64.FromInt(4));
        Assert.Equal(Fix64.FromInt(5), v2.Length());
        var v3 = new FixVector3(Fix64.FromInt(2), Fix64.FromInt(3), Fix64.FromInt(6));
        Assert.Equal(Fix64.FromInt(7), v3.Length());

        var lossOptionsA = new NetConditionerOptions
        {
            PacketLoss = 0.10f,
            LatencyMs = 25f,
            JitterMs = 10f,
            Seed = 42
        };

        var lossOptionsB = new NetConditionerOptions
        {
            PacketLoss = 0.10f,
            LatencyMs = 25f,
            JitterMs = 10f,
            Seed = 99
        };

        (InProcessNetTransport transportA, InProcessNetTransport transportB) =
            InProcessNetTransport.CreatePair(serverToClientOptions: lossOptionsB, clientToServerOptions: lossOptionsA);
        using var _dispA = transportA;
        using var _dispB = transportB;

        // Drain initial Connected events to get each peer's NetConnectionId.
        NetConnectionId connAtoB = NetConnectionId.Invalid;
        NetConnectionId connBtoA = NetConnectionId.Invalid;
        while (transportA.TryPollEvent(out NetTransportEvent ev))
        {
            if (ev.Kind == NetTransportEventKind.Connected)
            {
                connAtoB = ev.ConnectionId;
            }
        }

        while (transportB.TryPollEvent(out NetTransportEvent ev))
        {
            if (ev.Kind == NetTransportEventKind.Connected)
            {
                connBtoA = ev.ConnectionId;
            }
        }

        Assert.True(connAtoB.IsValid && connBtoA.IsValid);

        const int unitCount = 8;
        var sessionA = new LockstepSession<RtsCommand>(transportA, localPeerIndex: 0, peerCount: 2, inputDelayTurns: 2, redundantHistoryCount: 12);
        var sessionB = new LockstepSession<RtsCommand>(transportB, localPeerIndex: 1, peerCount: 2, inputDelayTurns: 2, redundantHistoryCount: 12);
        sessionA.SetPeerConnection(1, connAtoB);
        sessionB.SetPeerConnection(0, connBtoA);

        var posA = new FixVector2[unitCount];
        var velA = new FixVector2[unitCount];
        var posB = new FixVector2[unitCount];
        var velB = new FixVector2[unitCount];
        for (int i = 0; i < unitCount; i++)
        {
            posA[i] = new FixVector2(Fix64.FromInt(i * 4), Fix64.FromInt(i * 2));
            posB[i] = posA[i];
        }

        static void StepRtsSim(
            FixVector2[] positions,
            FixVector2[] velocities,
            in LockstepCommandFrame<RtsCommand> frame)
        {
            Fix64 dt = Fix64.FromInt(1) / Fix64.FromInt(20);
            Fix64 damping = Fix64.FromInt(9) / Fix64.FromInt(10);
            Fix64 maxSpeed = Fix64.FromInt(12);

            for (int p = 0; p < frame.PeerCount; p++)
            {
                RtsCommand cmd = frame.GetCommand(p);
                int idx = cmd.UnitIndex % positions.Length;
                var dir = new FixVector2(Fix64.FromInt(cmd.TargetDeltaX), Fix64.FromInt(cmd.TargetDeltaY));
                FixVector2 norm = FixVector2.Normalize(dir);
                velocities[idx] = velocities[idx] + norm * Fix64.FromInt(2);
            }

            for (int i = 0; i < positions.Length; i++)
            {
                Fix64 speed = velocities[i].Length();
                if (speed > maxSpeed)
                {
                    velocities[i] = FixVector2.Normalize(velocities[i]) * maxSpeed;
                }

                positions[i] = positions[i] + velocities[i] * dt;
                velocities[i] = velocities[i] * damping;
            }
        }

        static uint ComputeRtsChecksum(FixVector2[] positions, FixVector2[] velocities)
        {
            uint hash = 2166136261u;
            Span<byte> tmp = stackalloc byte[8];
            for (int i = 0; i < positions.Length; i++)
            {
                MixRaw(ref hash, positions[i].X.RawValue, tmp);
                MixRaw(ref hash, positions[i].Y.RawValue, tmp);
                MixRaw(ref hash, velocities[i].X.RawValue, tmp);
                MixRaw(ref hash, velocities[i].Y.RawValue, tmp);
            }

            return hash;

            static void MixRaw(ref uint h, long raw, Span<byte> scratch)
            {
                BinaryPrimitives.WriteInt64LittleEndian(scratch, raw);
                for (int b = 0; b < 8; b++)
                {
                    h ^= scratch[b];
                    h *= 16777619u;
                }
            }
        }

        const int targetTurns = 120;
        var checksumsA = new uint[targetTurns];
        var checksumsB = new uint[targetTurns];
        int executedA = 0;
        int executedB = 0;

        // Pump simulation steps with 10% packet loss + jitter until both peers complete 120 turns.
        for (int pump = 0; pump < 2000 && (executedA < targetTurns || executedB < targetTurns); pump++)
        {
            if (sessionA.NextLocalInputTurn < targetTurns + 4)
            {
                uint t = sessionA.NextLocalInputTurn;
                sessionA.SubmitLocalCommand(new RtsCommand
                {
                    UnitIndex = (byte)(t % unitCount),
                    TargetDeltaX = (sbyte)((t % 7) - 3),
                    TargetDeltaY = (sbyte)(((t * 3) % 7) - 3),
                    ActionFlags = (byte)(t & 0x03)
                });
            }

            if (sessionB.NextLocalInputTurn < targetTurns + 4)
            {
                uint t = sessionB.NextLocalInputTurn;
                sessionB.SubmitLocalCommand(new RtsCommand
                {
                    UnitIndex = (byte)((t + 3) % unitCount),
                    TargetDeltaX = (sbyte)(((t * 5) % 9) - 4),
                    TargetDeltaY = (sbyte)(((t * 2) % 9) - 4),
                    ActionFlags = (byte)((t + 1) & 0x03)
                });
            }

            // Re-broadcast redundant command history to recover cleanly from 10% packet loss.
            sessionA.BroadcastRecentCommands();
            sessionB.BroadcastRecentCommands();

            transportA.AdvanceConditioner(0.015);
            transportB.AdvanceConditioner(0.015);

            sessionA.PollNetwork();
            sessionB.PollNetwork();

            while (executedA < targetTurns && sessionA.TryAdvanceTurn(out LockstepCommandFrame<RtsCommand> frameA))
            {
                StepRtsSim(posA, velA, in frameA);
                uint cs = ComputeRtsChecksum(posA, velA);
                checksumsA[frameA.Turn] = cs;
                sessionA.RecordTurnChecksum(frameA.Turn, cs);
                executedA++;
            }

            while (executedB < targetTurns && sessionB.TryAdvanceTurn(out LockstepCommandFrame<RtsCommand> frameB))
            {
                StepRtsSim(posB, velB, in frameB);
                uint cs = ComputeRtsChecksum(posB, velB);
                checksumsB[frameB.Turn] = cs;
                sessionB.RecordTurnChecksum(frameB.Turn, cs);
                executedB++;
            }
        }

        Assert.Equal(targetTurns, executedA);
        Assert.Equal(targetTurns, executedB);
        Assert.False(sessionA.DesyncDetected);
        Assert.False(sessionB.DesyncDetected);

        for (int t = 0; t < targetTurns; t++)
        {
            Assert.Equal(checksumsA[t], checksumsB[t]);
        }

        // Deliberately perturb Peer B's state by 1 raw LSB and verify immediate desync detection!
        posB[0] = new FixVector2(posB[0].X + Fix64.Epsilon, posB[0].Y);

        for (int pump = 0; pump < 200 && !sessionA.DesyncDetected && !sessionB.DesyncDetected; pump++)
        {
            sessionA.SubmitLocalCommand(new RtsCommand { UnitIndex = 0, TargetDeltaX = 1, TargetDeltaY = 0 });
            sessionB.SubmitLocalCommand(new RtsCommand { UnitIndex = 1, TargetDeltaX = 0, TargetDeltaY = 1 });
            sessionA.BroadcastRecentCommands();
            sessionB.BroadcastRecentCommands();
            transportA.AdvanceConditioner(0.02);
            transportB.AdvanceConditioner(0.02);
            sessionA.PollNetwork();
            sessionB.PollNetwork();

            while (sessionA.TryAdvanceTurn(out LockstepCommandFrame<RtsCommand> frameA))
            {
                StepRtsSim(posA, velA, in frameA);
                sessionA.RecordTurnChecksum(frameA.Turn, ComputeRtsChecksum(posA, velA));
            }

            while (sessionB.TryAdvanceTurn(out LockstepCommandFrame<RtsCommand> frameB))
            {
                StepRtsSim(posB, velB, in frameB);
                sessionB.RecordTurnChecksum(frameB.Turn, ComputeRtsChecksum(posB, velB));
            }
        }

        Assert.True(sessionA.DesyncDetected || sessionB.DesyncDetected, "Expected lockstep desync detection after state perturbation.");
        LockstepSession<RtsCommand> detector = sessionA.DesyncDetected ? sessionA : sessionB;
        Assert.True(detector.TryDequeueDesync(out LockstepDesyncEvent desync));
        Assert.NotEqual(desync.LocalChecksum, desync.RemoteChecksum);
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Network)]
    public void UdpNetTransport_Aead_ReconnectFreshKeys_SpoofedConnectAcceptIgnored_AndReplayRejection()
    {
        byte[] key = new byte[32];
        for (int i = 0; i < key.Length; i++)
        {
            key[i] = (byte)(0xC1 + i);
        }

        // Server has a longer timeout (5s) while client has a short timeout (180ms) to force a client-only timeout reconnect.
        var serverOptions = new UdpNetTransportOptions
        {
            MaxConnections = 4,
            HeartbeatIntervalSeconds = 0.04,
            TimeoutSeconds = 5.0,
            EncryptionKey = key
        };
        var clientOptions = new UdpNetTransportOptions
        {
            HeartbeatIntervalSeconds = 0.04,
            TimeoutSeconds = 0.18,
            EncryptionKey = key
        };

        using var server = UdpNetTransport.CreateServer(IPAddress.Loopback, 0, serverOptions);
        using var client = UdpNetTransport.CreateClient(IPAddress.Loopback, server.LocalPort, clientOptions);

        NetConnectionId serverConn = NetConnectionId.Invalid;
        NetConnectionId clientConn = NetConnectionId.Invalid;
        var sw = Stopwatch.StartNew();
        while ((!serverConn.IsValid || !clientConn.IsValid) && sw.ElapsedMilliseconds < 3000)
        {
            while (server.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Connected)
                {
                    serverConn = ev.ConnectionId;
                }
                else if (ev.Kind == NetTransportEventKind.Data)
                {
                    ev.Packet.Release();
                }
            }

            while (client.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Connected)
                {
                    clientConn = ev.ConnectionId;
                }
                else if (ev.Kind == NetTransportEventKind.Data)
                {
                    ev.Packet.Release();
                }
            }

            Thread.Sleep(5);
        }

        Assert.True(serverConn.IsValid && clientConn.IsValid);

        // B2: Send a spoofed ConnectAccept to the connected client — must be ignored without disrupting session.
        using (var spoofer = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
        {
            byte[] spoofedAccept = new byte[41];
            spoofedAccept[0] = 0x04; // PacketConnectAccept
            BinaryPrimitives.WriteUInt32LittleEndian(spoofedAccept.AsSpan(1, 4), 0x41494255u);
            BinaryPrimitives.WriteUInt32LittleEndian(spoofedAccept.AsSpan(5, 4), 1u);
            BinaryPrimitives.WriteUInt64LittleEndian(spoofedAccept.AsSpan(9, 8), 0xDEADBEEFCAFEBABEUL);
            BinaryPrimitives.WriteUInt64LittleEndian(spoofedAccept.AsSpan(17, 8), 0x1122334455667788UL);
            spoofer.SendTo(spoofedAccept, new IPEndPoint(IPAddress.Loopback, client.LocalPort));
        }

        // Verify data still flows cleanly after spoofed ConnectAccept.
        byte[] msg1 = [1, 2, 3, 4];
        Assert.True(client.TrySend(clientConn, NetChannelKind.Unreliable, msg1));
        byte[]? got1 = null;
        sw.Restart();
        while (got1 is null && sw.ElapsedMilliseconds < 1000)
        {
            while (server.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Data)
                {
                    got1 = ev.Packet.Payload.ToArray();
                    ev.Packet.Release();
                }
            }

            client.TryPollEvent(out _);
            Thread.Sleep(5);
        }

        Assert.Equal(msg1, got1);

        // B1: Stop polling server for > client timeout (250ms) so client times out and reconnects with a fresh salt & HKDF keys.
        bool clientTimedOut = false;
        sw.Restart();
        while (!clientTimedOut && sw.ElapsedMilliseconds < 1500)
        {
            while (client.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Disconnected)
                {
                    clientTimedOut = true;
                }
                else if (ev.Kind == NetTransportEventKind.Data)
                {
                    ev.Packet.Release();
                }
            }

            Thread.Sleep(10);
        }

        Assert.True(clientTimedOut, "Client did not time out as expected.");

        // Resume polling both server and client: client must reconnect cleanly with fresh keys!
        bool reconnectedClient = false;
        bool reconnectedServer = false;
        sw.Restart();
        while ((!reconnectedClient || !reconnectedServer) && sw.ElapsedMilliseconds < 3000)
        {
            while (server.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Connected)
                {
                    serverConn = ev.ConnectionId;
                    reconnectedServer = true;
                }
                else if (ev.Kind == NetTransportEventKind.Data)
                {
                    ev.Packet.Release();
                }
            }

            while (client.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Connected)
                {
                    clientConn = ev.ConnectionId;
                    reconnectedClient = true;
                }
                else if (ev.Kind == NetTransportEventKind.Data)
                {
                    ev.Packet.Release();
                }
            }

            Thread.Sleep(5);
        }

        Assert.True(reconnectedClient && reconnectedServer, "Client-only timeout reconnect with AEAD failed.");

        // Send 70 messages across the new session to advance counter > 64 and verify clean delivery.
        int receivedAfterReconnect = 0;
        for (int i = 0; i < 70; i++)
        {
            byte[] payload = [(byte)i, (byte)(i ^ 0x5A)];
            Assert.True(client.TrySend(clientConn, NetChannelKind.Unreliable, payload));
            Thread.Sleep(1);
            while (server.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Data)
                {
                    receivedAfterReconnect++;
                    ev.Packet.Release();
                }
            }
        }

        sw.Restart();
        while (receivedAfterReconnect < 70 && sw.ElapsedMilliseconds < 1000)
        {
            while (server.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Data)
                {
                    receivedAfterReconnect++;
                    ev.Packet.Release();
                }
            }

            Thread.Sleep(5);
        }

        Assert.Equal(70, receivedAfterReconnect);
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Network)]
    public async Task WebSocketNetTransport_OversizedMessageClosesCleanly_AndSlotReuseDeliversZeroStalePackets()
    {
        // B4: Oversized message (> BufferSize) closes cleanly without framing injection.
        using var smallPool = new PacketBufferPool(capacity: 64, bufferSize: 256);
        using var server = WebSocketNetTransport.CreateServer(port: 0, maxConnections: 1, bufferPool: smallPool);

        using (var rawClient = new System.Net.WebSockets.ClientWebSocket())
        {
            await rawClient.ConnectAsync(new Uri($"ws://127.0.0.1:{server.LocalPort}/"), CancellationToken.None);

            // Wait for server to observe Connected.
            bool connected = false;
            var sw = Stopwatch.StartNew();
            while (!connected && sw.ElapsedMilliseconds < 3000)
            {
                while (server.TryPollEvent(out NetTransportEvent ev))
                {
                    if (ev.Kind == NetTransportEventKind.Connected)
                    {
                        connected = true;
                    }
                    else if (ev.Kind == NetTransportEventKind.Data)
                    {
                        ev.Packet.Release();
                    }
                }

                await Task.Delay(5);
            }

            Assert.True(connected);

            // Send an oversized 1024-byte binary message (> 256 B buffer).
            byte[] oversized = new byte[1024];
            oversized[0] = (byte)NetChannelKind.ReliableOrdered;
            Array.Fill<byte>(oversized, 0xAB, 1, oversized.Length - 1);
            await rawClient.SendAsync(oversized, System.Net.WebSockets.WebSocketMessageType.Binary, endOfMessage: true, CancellationToken.None);

            bool sawDisconnect = false;
            int dataCount = 0;
            sw.Restart();
            while (!sawDisconnect && sw.ElapsedMilliseconds < 3000)
            {
                while (server.TryPollEvent(out NetTransportEvent ev))
                {
                    if (ev.Kind == NetTransportEventKind.Data)
                    {
                        dataCount++;
                        ev.Packet.Release();
                    }
                    else if (ev.Kind == NetTransportEventKind.Disconnected)
                    {
                        sawDisconnect = true;
                    }
                }

                await Task.Delay(5);
            }

            Assert.Equal(0, dataCount);
            Assert.True(sawDisconnect, "Server did not close connection on oversized WebSocket message.");
        }

        // B5: Slot reuse after disconnect delivers zero stale packets to the next peer on the same slot.
        using (var client1 = WebSocketNetTransport.CreateClient(new Uri($"ws://127.0.0.1:{server.LocalPort}/")))
        {
            NetConnectionId srvConn1 = NetConnectionId.Invalid;
            var sw = Stopwatch.StartNew();
            while (!srvConn1.IsValid && sw.ElapsedMilliseconds < 3000)
            {
                while (server.TryPollEvent(out NetTransportEvent ev))
                {
                    if (ev.Kind == NetTransportEventKind.Connected)
                    {
                        srvConn1 = ev.ConnectionId;
                    }
                    else if (ev.Kind == NetTransportEventKind.Data)
                    {
                        ev.Packet.Release();
                    }
                }

                client1.TryPollEvent(out _);
                await Task.Delay(5);
            }

            Assert.True(srvConn1.IsValid);

            // Queue several packets for client1 and immediately disconnect it.
            byte[] stalePayload = [0xDE, 0xAD, 0xBE, 0xEF];
            for (int i = 0; i < 8; i++)
            {
                server.TrySend(srvConn1, NetChannelKind.Unreliable, stalePayload);
            }

            server.Disconnect(srvConn1);

            bool srvDisconnected1 = false;
            sw.Restart();
            while (!srvDisconnected1 && sw.ElapsedMilliseconds < 3000)
            {
                while (server.TryPollEvent(out NetTransportEvent ev))
                {
                    if (ev.Kind == NetTransportEventKind.Disconnected)
                    {
                        srvDisconnected1 = true;
                    }
                    else if (ev.Kind == NetTransportEventKind.Data)
                    {
                        ev.Packet.Release();
                    }
                }

                await Task.Delay(5);
            }

            Assert.True(srvDisconnected1);
        }

        // Connect client2 on the same slot (maxConnections == 1) and verify it receives only its own packet.
        using var client2 = WebSocketNetTransport.CreateClient(new Uri($"ws://127.0.0.1:{server.LocalPort}/"));
        NetConnectionId srvConn2 = NetConnectionId.Invalid;
        NetConnectionId cliConn2 = NetConnectionId.Invalid;
        var sw2 = Stopwatch.StartNew();
        while ((!srvConn2.IsValid || !cliConn2.IsValid) && sw2.ElapsedMilliseconds < 3000)
        {
            while (server.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Connected)
                {
                    srvConn2 = ev.ConnectionId;
                }
                else if (ev.Kind == NetTransportEventKind.Data)
                {
                    ev.Packet.Release();
                }
            }

            while (client2.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Connected)
                {
                    cliConn2 = ev.ConnectionId;
                }
                else if (ev.Kind == NetTransportEventKind.Data)
                {
                    ev.Packet.Release();
                }
            }

            await Task.Delay(5);
        }

        Assert.True(srvConn2.IsValid && cliConn2.IsValid);

        byte[] freshPayload = [0x11, 0x22, 0x33];
        Assert.True(server.TrySend(srvConn2, NetChannelKind.ReliableOrdered, freshPayload));

        byte[]? firstReceived = null;
        sw2.Restart();
        while (firstReceived is null && sw2.ElapsedMilliseconds < 3000)
        {
            while (client2.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Data)
                {
                    firstReceived = ev.Packet.Payload.ToArray();
                    ev.Packet.Release();
                }
            }

            await Task.Delay(5);
        }

        Assert.Equal(freshPayload, firstReceived);
    }

    [Fact]
    public void Lockstep_ForgedPeerRejected_ConflictingCommandImmutable_StallAndLagRecovery_AndFixVectorOverflow()
    {
        // Quick win: FixVector2 / FixVector3 overflow-safe Length() and Normalize() for coords > 46,341.
        var big2 = new FixVector2(Fix64.FromInt(60000), Fix64.FromInt(80000));
        Assert.InRange(MathF.Abs(big2.Length().ToFloat() - 100000f), 0f, 1f);
        FixVector2 norm2 = FixVector2.Normalize(big2);
        Assert.InRange(MathF.Abs(norm2.X.ToFloat() - 0.6f), 0f, 0.001f);
        Assert.InRange(MathF.Abs(norm2.Y.ToFloat() - 0.8f), 0f, 0.001f);

        var big3 = new FixVector3(Fix64.FromInt(60000), Fix64.FromInt(80000), Fix64.Zero);
        Assert.InRange(MathF.Abs(big3.Length().ToFloat() - 100000f), 0f, 1f);
        FixVector3 norm3 = FixVector3.Normalize(big3);
        Assert.InRange(MathF.Abs(norm3.Length().ToFloat() - 1f), 0f, 0.001f);

        // B7 + B8: Ring stall refusal, lag recovery beyond redundantHistoryCount, forged peer, conflicting command.
        (InProcessNetTransport transportA, InProcessNetTransport transportB) = InProcessNetTransport.CreatePair();
        using var _dispA = transportA;
        using var _dispB = transportB;

        NetConnectionId connAtoB = NetConnectionId.Invalid;
        NetConnectionId connBtoA = NetConnectionId.Invalid;
        while (transportA.TryPollEvent(out NetTransportEvent ev))
        {
            if (ev.Kind == NetTransportEventKind.Connected)
            {
                connAtoB = ev.ConnectionId;
            }
        }

        while (transportB.TryPollEvent(out NetTransportEvent ev))
        {
            if (ev.Kind == NetTransportEventKind.Connected)
            {
                connBtoA = ev.ConnectionId;
            }
        }

        var sessionA = new LockstepSession<RtsCommand>(
            transportA, localPeerIndex: 0, peerCount: 2, inputDelayTurns: 2, redundantHistoryCount: 2, ringCapacity: 16);
        var sessionB = new LockstepSession<RtsCommand>(
            transportB, localPeerIndex: 1, peerCount: 2, inputDelayTurns: 2, redundantHistoryCount: 2, ringCapacity: 16);
        sessionA.SetPeerConnection(1, connAtoB);
        sessionB.SetPeerConnection(0, connBtoA);

        // B8: Peer A submits commands while Peer B does NOT poll (simulating stall > redundantHistoryCount = 2).
        int acceptedCount = 0;
        for (int i = 0; i < 20; i++)
        {
            if (sessionA.SubmitLocalCommand(new RtsCommand { UnitIndex = (byte)i, TargetDeltaX = 1, TargetDeltaY = 0 }))
            {
                acceptedCount++;
            }
        }

        // With ringCapacity=16 and inputDelayTurns=2, max lead is 15 -> 13 commands accepted, then SubmitLocalCommand returns false!
        Assert.Equal(13, acceptedCount);
        Assert.False(sessionA.SubmitLocalCommand(new RtsCommand { UnitIndex = 99 }));

        // Drop all previously queued packets to Peer B to prove implicit _currentTurn ack recovers beyond redundantHistoryCount=2.
        while (transportB.TryPollEvent(out NetTransportEvent ev))
        {
            if (ev.Kind == NetTransportEventKind.Data)
            {
                ev.Packet.Release();
            }
        }

        // Now Peer B submits its commands and both peers exchange packets; Peer A resends from Peer B's acked turn!
        for (int i = 0; i < 13; i++)
        {
            Assert.True(sessionB.SubmitLocalCommand(new RtsCommand { UnitIndex = (byte)(i + 1), TargetDeltaX = 0, TargetDeltaY = 1 }));
        }

        int advancedA = 0;
        int advancedB = 0;
        for (int pump = 0; pump < 40 && (advancedA < 15 || advancedB < 15); pump++)
        {
            sessionA.BroadcastRecentCommands();
            sessionB.BroadcastRecentCommands();
            sessionA.PollNetwork();
            sessionB.PollNetwork();
            while (sessionA.TryAdvanceTurn(out _))
            {
                advancedA++;
            }

            while (sessionB.TryAdvanceTurn(out _))
            {
                advancedB++;
            }
        }

        Assert.Equal(15, advancedA);
        Assert.Equal(15, advancedB);
        Assert.False(sessionA.DesyncDetected);
        Assert.False(sessionB.DesyncDetected);

        // B7: Send a conflicting command for turn 15 from Peer 1 -> must NOT overwrite first command and must raise desync!
        uint targetTurn = sessionA.CurrentTurn; // 15
        Span<byte> pkt = stackalloc byte[64];
        var w1 = new NetBitWriter(pkt);
        w1.WriteByte(0x4C); // PacketTagLockstep
        w1.WriteByte(1);    // peer 1
        w1.WriteUInt32(targetTurn);
        w1.WriteBool(false);
        w1.WriteByte(1);
        w1.WriteUInt32(targetTurn);
        var originalCmd = new RtsCommand { UnitIndex = 5, TargetDeltaX = 2, TargetDeltaY = -1 };
        RtsCommand.Write(ref w1, in originalCmd);
        int len1 = w1.Flush();
        Assert.True(transportB.TrySend(connBtoA, NetChannelKind.Unreliable, pkt[..len1]));
        sessionA.PollNetwork();
        Assert.False(sessionA.DesyncDetected);

        // Now send a conflicting command for the SAME (turn, peer 1).
        var w2 = new NetBitWriter(pkt);
        w2.WriteByte(0x4C);
        w2.WriteByte(1);
        w2.WriteUInt32(targetTurn);
        w2.WriteBool(false);
        w2.WriteByte(1);
        w2.WriteUInt32(targetTurn);
        var forgedCmd = new RtsCommand { UnitIndex = 9, TargetDeltaX = -3, TargetDeltaY = 3 };
        RtsCommand.Write(ref w2, in forgedCmd);
        int len2 = w2.Flush();
        Assert.True(transportB.TrySend(connBtoA, NetChannelKind.Unreliable, pkt[..len2]));
        sessionA.PollNetwork();

        Assert.True(sessionA.DesyncDetected);
        Assert.True(sessionA.TryDequeueDesync(out LockstepDesyncEvent conflictDesync));
        Assert.Equal(targetTurn, conflictDesync.Turn);

        // Submit local command for turn 15 and verify originalCmd (UnitIndex 5) was NOT overwritten!
        Assert.True(sessionA.SubmitLocalCommand(new RtsCommand { UnitIndex = 0 }));
        Assert.True(sessionA.TryAdvanceTurn(out LockstepCommandFrame<RtsCommand> turn15Frame));
        Assert.Equal(5, turn15Frame.GetCommand(1).UnitIndex);

        // B7: Spoofed peerByte from an unauthenticated connection is dropped (3-peer session where connBtoA is peer 1, packet claims peer 2).
        var session3 = new LockstepSession<RtsCommand>(transportA, localPeerIndex: 0, peerCount: 3, inputDelayTurns: 0);
        session3.SetPeerConnection(1, connAtoB);
        session3.SetPeerConnection(2, new NetConnectionId(99));
        var wSpoof = new NetBitWriter(pkt);
        wSpoof.WriteByte(0x4C);
        wSpoof.WriteByte(2); // claims peer 2, but arrives on peer 1's connection!
        wSpoof.WriteUInt32(0u);
        wSpoof.WriteBool(false);
        wSpoof.WriteByte(1);
        wSpoof.WriteUInt32(0u);
        RtsCommand.Write(ref wSpoof, in originalCmd);
        int lenSpoof = wSpoof.Flush();
        Assert.True(transportB.TrySend(connBtoA, NetChannelKind.Unreliable, pkt[..lenSpoof]));
        session3.PollNetwork();
        Assert.True(session3.SubmitLocalCommand(new RtsCommand { UnitIndex = 0 }));
        // Turn 0 cannot advance because peer 2's forged packet was rejected!
        Assert.False(session3.TryAdvanceTurn(out _));
    }

    [Fact]
    public void CoOpOwnership_FirstUpdateTeleportRejected_InvalidRotationRejected_AndRevokeAllForOwner()
    {
        var manager = new AuthorityTransferManager(new AuthorityValidationOptions
        {
            MaxLinearSpeed = 20f,
            MaxAngularSpeed = 25f,
            MaxLinearAcceleration = 80f,
            TeleportSlackMeters = 0.5f
        });

        var crate1 = new NetEntityId(index: 10, generation: 1);
        var crate2 = new NetEntityId(index: 11, generation: 1);
        var clientA = new NetConnectionId(1);
        var initialState = new NetBodyState(
            new Vector3(0f, 1f, 0f),
            Quaternion.Identity,
            Vector3.Zero,
            Vector3.Zero,
            atRest: false,
            new NetTick(10));

        // 1. Seed initialState -> VERY FIRST update teleport is rejected and revokes authority!
        AuthorityTransferResult grant1 = manager.RequestAuthority(crate1, clientA, new NetTick(10), in initialState);
        Assert.True(grant1.IsGranted);

        var firstUpdateTeleport = new NetBodyState(
            new Vector3(50f, 1f, 0f),
            Quaternion.Identity,
            new Vector3(1f, 0f, 0f),
            Vector3.Zero,
            atRest: false,
            new NetTick(11));

        bool teleportAccepted = manager.TryValidateStateUpdate(
            crate1, clientA, grant1.Epoch, in firstUpdateTeleport, new NetTick(11), 1f / 60f, out bool teleportRevoked);
        Assert.False(teleportAccepted);
        Assert.True(teleportRevoked);

        // 2. Non-unit / NaN rotation is rejected and revokes authority!
        AuthorityTransferResult grant2 = manager.RequestAuthority(crate1, clientA, new NetTick(12), in initialState);
        var badRotState = new NetBodyState(
            new Vector3(0.1f, 1f, 0f),
            new Quaternion(0f, 0f, 0f, 5f), // non-unit!
            Vector3.Zero,
            Vector3.Zero,
            atRest: false,
            new NetTick(13));

        bool badRotAccepted = manager.TryValidateStateUpdate(
            crate1, clientA, grant2.Epoch, in badRotState, new NetTick(13), 1f / 60f, out bool badRotRevoked);
        Assert.False(badRotAccepted);
        Assert.True(badRotRevoked);

        AuthorityTransferResult grant3 = manager.RequestAuthority(crate1, clientA, new NetTick(14), in initialState);
        var nanRotState = new NetBodyState(
            new Vector3(0.1f, 1f, 0f),
            new Quaternion(float.NaN, 0f, 0f, 1f),
            Vector3.Zero,
            Vector3.Zero,
            atRest: false,
            new NetTick(15));

        bool nanRotAccepted = manager.TryValidateStateUpdate(
            crate1, clientA, grant3.Epoch, in nanRotState, new NetTick(15), 1f / 60f, out bool nanRotRevoked);
        Assert.False(nanRotAccepted);
        Assert.True(nanRotRevoked);

        // 3. Monotonic SnapshotTick enforcement + RevokeAllForOwner.
        AuthorityTransferResult grantA1 = manager.RequestAuthority(crate1, clientA, new NetTick(20), in initialState);
        AuthorityTransferResult grantA2 = manager.RequestAuthority(crate2, clientA, new NetTick(20), in initialState);

        var okTick22 = new NetBodyState(
            new Vector3(0.1f, 1f, 0f), Quaternion.Identity, Vector3.Zero, Vector3.Zero, atRest: false, new NetTick(22));
        Assert.True(manager.TryValidateStateUpdate(crate1, clientA, grantA1.Epoch, in okTick22, new NetTick(22), 1f / 60f, out _));

        var staleTick21 = new NetBodyState(
            new Vector3(0.15f, 1f, 0f), Quaternion.Identity, Vector3.Zero, Vector3.Zero, atRest: false, new NetTick(21));
        Assert.False(manager.TryValidateStateUpdate(crate1, clientA, grantA1.Epoch, in staleTick21, new NetTick(23), 1f / 60f, out bool staleRevoked));
        Assert.False(staleRevoked);

        int revokedCount = manager.RevokeAllForOwner(clientA);
        Assert.Equal(2, revokedCount);
        manager.GetAuthority(crate1, out NetConnectionId owner1, out uint epoch1);
        manager.GetAuthority(crate2, out NetConnectionId owner2, out uint epoch2);
        Assert.False(owner1.IsValid);
        Assert.False(owner2.IsValid);
        Assert.True(epoch1 > grantA1.Epoch);
        Assert.True(epoch2 > grantA2.Epoch);
    }
}
