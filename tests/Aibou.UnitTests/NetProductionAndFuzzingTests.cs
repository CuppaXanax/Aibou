using System.Net;
using System.Net.Sockets;
using System.Numerics;
using Aibou.Networking;
using Aibou.World;
using Aibou.World.Networking;
using Xunit;

namespace Aibou.UnitTests;

/// <summary>
/// Production hardening tests covering deterministic 10,000-packet protocol fuzzing,
/// sparse baseline eviction and bit-exact recovery under extreme RTT/jitter/burst-loss/reordering,
/// smooth explicit memory budgets across 64 vs 65 connections, and zero-allocation quality/prediction telemetry.
/// </summary>
[Collection("AllocationGate")]
public sealed class NetProductionAndFuzzingTests
{
    private static NetComponentRegistry CreateTransformRegistry()
    {
        var registry = new NetComponentRegistry();
        registry.Register<NetTransform3D>(new NetTransform3DSerializer());
        return registry;
    }

    private static byte[] CreateTestKey()
    {
        var key = new byte[32];
        for (int i = 0; i < key.Length; i++)
        {
            key[i] = (byte)(0xC3u ^ (i * 13));
        }
        return key;
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Network)]
    public void ProtocolFuzzer_TenThousandMalformedPackets_ZeroExceptionsZeroCorruptionAndCleanConvergence()
    {
        NetComponentRegistry registry = CreateTransformRegistry();
        using var serverWorld = new EntityWorld(maxEntities: 128);
        using var clientWorld = new EntityWorld(maxEntities: 128);

        var serverMgr = new ReplicationManager(
            ReplicationRole.Server,
            registry,
            maxNetEntities: 64,
            maxLocalEntities: 128,
            maxConnections: 4,
            maxPacketsPerTick: 4,
            baselineRingDepth: 4,
            maxInScopePerConnection: 64);

        var clientMgr = new ReplicationManager(
            ReplicationRole.Client,
            registry,
            maxNetEntities: 64,
            maxLocalEntities: 128,
            maxConnections: 1,
            maxPacketsPerTick: 4,
            baselineRingDepth: 4,
            maxInScopePerConnection: 64);

        var serverTf = serverWorld.Table<NetTransform3D>();
        var entities = new EntityId[8];
        var netIds = new NetEntityId[8];
        for (int i = 0; i < entities.Length; i++)
        {
            Entity e = serverWorld.Spawn();
            entities[i] = e.Id;
            serverTf.Set(e.Id, new NetTransform3D(new Vector3(i * 3.0f, 1.0f, -i * 2.0f), Quaternion.Identity));
            netIds[i] = serverMgr.Replicate(e.Id);
        }

        // 1. Establish a real loopback UDP+AEAD connection and sync initial entities cleanly.
        byte[] psk = CreateTestKey();
        var serverPool = new PacketBufferPool(capacity: 512);
        var clientPool = new PacketBufferPool(capacity: 512);
        using var serverUdp = UdpNetTransport.CreateServer(
            IPAddress.Loopback,
            port: 0,
            new UdpNetTransportOptions
            {
                MaxConnections = 4,
                ConnectToken = 0xF00D_1234u,
                EncryptionKey = psk,
                BufferPool = serverPool,
                TimeoutSeconds = 30.0,
                HeartbeatIntervalSeconds = 2.0,
            });
        using var clientUdp = UdpNetTransport.CreateClient(
            IPAddress.Loopback,
            serverUdp.LocalPort,
            new UdpNetTransportOptions
            {
                ConnectToken = 0xF00D_1234u,
                EncryptionKey = psk,
                BufferPool = clientPool,
                TimeoutSeconds = 30.0,
                HeartbeatIntervalSeconds = 2.0,
            });

        uint tick = 1;
        for (int i = 0; i < 200 && (!clientUdp.IsConnected || serverUdp.ActivePeerCount < 1); i++)
        {
            serverMgr.ProcessTransportEvents(serverUdp, serverWorld);
            clientMgr.ProcessTransportEvents(clientUdp, clientWorld);
            Thread.Sleep(2);
        }
        Assert.True(clientUdp.IsConnected);
        Assert.Equal(1, serverUdp.ActivePeerCount);

        for (int i = 0; i < 10; i++, tick++)
        {
            serverMgr.ProcessTransportEvents(serverUdp, serverWorld);
            serverMgr.FlushTick(serverWorld, serverUdp, new NetTick(tick));
            Thread.Sleep(1);
            clientMgr.ProcessTransportEvents(clientUdp, clientWorld);
            clientMgr.FlushTick(clientWorld, clientUdp, new NetTick(tick));
        }
        Assert.Equal(entities.Length, clientMgr.EntityMap.Count);

        // 2. Capture real serialized server packets (OpCreate, OpUpdate, OpDestroy) as fuzz mutation seeds.
        var realSeeds = new List<byte[]>(8);
        {
            using var seedServerWorld = new EntityWorld(maxEntities: 32);
            using var seedClientWorld = new EntityWorld(maxEntities: 32);
            var seedServerMgr = new ReplicationManager(ReplicationRole.Server, registry, maxNetEntities: 16, maxLocalEntities: 32, maxConnections: 2, maxPacketsPerTick: 2, baselineRingDepth: 4, maxInScopePerConnection: 16);
            var seedClientMgr = new ReplicationManager(ReplicationRole.Client, registry, maxNetEntities: 16, maxLocalEntities: 32, maxConnections: 1, maxPacketsPerTick: 2, baselineRingDepth: 4, maxInScopePerConnection: 16);
            using var seedTransport = new PacketCaptureTransport(realSeeds);

            var seedTf = seedServerWorld.Table<NetTransform3D>();
            Entity se = seedServerWorld.Spawn();
            seedTf.Set(se.Id, new NetTransform3D(new Vector3(4f, 1f, -2f), Quaternion.Identity));
            seedServerMgr.Replicate(se.Id);

            seedTransport.EnqueueServerConnect(new NetConnectionId(1));
            seedServerMgr.ProcessTransportEvents(seedTransport, seedServerWorld);

            // Tick 1: OpCreate
            seedServerMgr.FlushTick(seedServerWorld, seedTransport, new NetTick(1));
            seedClientMgr.ProcessTransportEvents(seedTransport.ClientSide, seedClientWorld);
            seedClientMgr.FlushTick(seedClientWorld, seedTransport.ClientSide, new NetTick(1));
            seedServerMgr.ProcessTransportEvents(seedTransport, seedServerWorld);

            // Tick 2: OpUpdate
            seedTf.Set(se.Id, new NetTransform3D(new Vector3(9f, 2f, -5f), Quaternion.Identity));
            seedServerMgr.FlushTick(seedServerWorld, seedTransport, new NetTick(2));
            seedClientMgr.ProcessTransportEvents(seedTransport.ClientSide, seedClientWorld);
            seedClientMgr.FlushTick(seedClientWorld, seedTransport.ClientSide, new NetTick(2));
            seedServerMgr.ProcessTransportEvents(seedTransport, seedServerWorld);

            // Tick 3: OpDestroy
            seedServerMgr.StopReplicating(se.Id);
            seedServerWorld.Despawn(se.Id);
            seedServerMgr.FlushTick(seedServerWorld, seedTransport, new NetTick(3));
        }
        Assert.True(realSeeds.Count >= 3, $"Expected at least 3 real server packet seeds (OpCreate/OpUpdate/OpDestroy), got {realSeeds.Count}.");

        // 3. Feed 10,000 deterministic malformed packets into NetBitReader, a dedicated ReplicationManager.ProcessTransportEvents
        //    target (verifying zero unhandled exceptions even without transport AEAD), and real raw UDP datagrams into
        //    the live AEAD UdpNetTransport server & client (verifying AEAD rejects all tampered packets with 0 corruption).
        using var captureTransport = new FuzzTransport(128);
        using var fuzzWorld = new EntityWorld(maxEntities: 64);
        var fuzzMgr = new ReplicationManager(
            ReplicationRole.Client,
            registry,
            maxNetEntities: 64,
            maxLocalEntities: 64,
            maxConnections: 1,
            maxPacketsPerTick: 4,
            baselineRingDepth: 4,
            maxInScopePerConnection: 64);

        var rng = new Random(0x5EED_F022);
        var fuzzBuf = new byte[2048];
        using var rawAttackerSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        var serverEndpoint = new IPEndPoint(IPAddress.Loopback, serverUdp.LocalPort);
        var clientEndpoint = new IPEndPoint(IPAddress.Loopback, clientUdp.LocalPort);

        for (int i = 0; i < 10_000; i++)
        {
            byte[] seedPkt = realSeeds[i % realSeeds.Count];
            int mode = i % 4;
            int len;
            switch (mode)
            {
                case 0: // Truncated real server packet (0..len-1 bytes)
                    len = rng.Next(0, seedPkt.Length);
                    seedPkt.AsSpan(0, len).CopyTo(fuzzBuf);
                    break;
                case 1: // Bit-flipped real server packet (OpCreate / OpUpdate / OpDestroy)
                    len = seedPkt.Length;
                    seedPkt.AsSpan(0, len).CopyTo(fuzzBuf);
                    int flips = rng.Next(1, 6);
                    for (int f = 0; f < flips; f++)
                    {
                        fuzzBuf[rng.Next(len)] ^= (byte)(1 << rng.Next(8));
                    }
                    break;
                case 2: // Oversized garbage (> MTU)
                    len = rng.Next(1250, 2000);
                    rng.NextBytes(fuzzBuf.AsSpan(0, len));
                    break;
                default: // Random length garbage (0..256 bytes)
                    len = rng.Next(0, 257);
                    rng.NextBytes(fuzzBuf.AsSpan(0, len));
                    break;
            }

            ReadOnlySpan<byte> packetSpan = fuzzBuf.AsSpan(0, len);

            // Fuzz NetBitReader directly (must never throw).
            var reader = new NetBitReader(packetSpan);
            _ = NetPacketHeader.TryRead(ref reader, out _);
            _ = reader.TryReadBits(rng.Next(1, 33), out _);
            _ = reader.TryReadVarUInt(out _);
            _ = reader.TryReadUInt32(out _);

            // Fuzz ReplicationManager.ProcessTransportEvents directly (must never throw even if EntityRegistry fills).
            captureTransport.EnqueueMalformed(new NetConnectionId(1), packetSpan);
            fuzzMgr.ProcessTransportEvents(captureTransport, fuzzWorld);

            // Fuzz live UdpNetTransport (AEAD) server AND client with real OS UDP malformed datagrams.
            if (i < 250 && len > 0 && len <= 1450)
            {
                rawAttackerSocket.SendTo(fuzzBuf, 0, len, SocketFlags.None, serverEndpoint);
                rawAttackerSocket.SendTo(fuzzBuf, 0, len, SocketFlags.None, clientEndpoint);
                if ((i & 15) == 15)
                {
                    serverMgr.ProcessTransportEvents(serverUdp, serverWorld);
                    clientMgr.ProcessTransportEvents(clientUdp, clientWorld);
                }
            }
        }

        // Flush deferred despawns and assert zero leaked half-constructed entities in the fuzzed world!
        fuzzWorld.EndFrame(0f);
        Assert.Equal(fuzzMgr.EntityMap.Count, fuzzWorld.Registry.ActiveCount);

        // Drain any remaining malformed UDP datagrams on both AEAD endpoints.
        Thread.Sleep(5);
        serverMgr.ProcessTransportEvents(serverUdp, serverWorld);
        clientMgr.ProcessTransportEvents(clientUdp, clientWorld);
        Assert.True(serverUdp.RejectedPacketCount > 0, "AEAD server should reject malformed raw UDP datagrams.");

        // 4. Verify zero corruption of all live entities AND clean convergence once valid packets resume!
        Assert.Equal(entities.Length, clientMgr.EntityMap.Count);
        for (int i = 0; i < entities.Length; i++)
        {
            Assert.True(clientMgr.EntityMap.TryGetEntity(netIds[i], out EntityId liveEnt));
            Assert.True(clientWorld.IsAlive(liveEnt));
        }

        for (int i = 0; i < entities.Length; i++)
        {
            serverTf.Set(entities[i], new NetTransform3D(new Vector3(50f + (i * 2f), 2f, -10f + i), Quaternion.Identity));
        }

        for (int s = 0; s < 16; s++, tick++)
        {
            serverMgr.ProcessTransportEvents(serverUdp, serverWorld);
            serverMgr.FlushTick(serverWorld, serverUdp, new NetTick(tick));
            Thread.Sleep(2);
            clientMgr.ProcessTransportEvents(clientUdp, clientWorld);
            clientMgr.FlushTick(clientWorld, clientUdp, new NetTick(tick));
        }

        var clientTf = clientWorld.Table<NetTransform3D>();
        for (int i = 0; i < entities.Length; i++)
        {
            Assert.True(clientMgr.EntityMap.TryGetEntity(netIds[i], out EntityId localEnt));
            Assert.True(clientWorld.IsAlive(localEnt));
            NetTransform3D expected = serverTf.GetRef(entities[i]);
            NetTransform3D actual = clientTf.GetRef(localEnt);
            Assert.True(
                Vector3.Distance(expected.Position, actual.Position) < 0.02f,
                $"Entity {i} failed to converge cleanly after fuzzing: expected {expected.Position}, got {actual.Position}.");
        }

        serverPool.Dispose();
        clientPool.Dispose();
    }

    [Fact]
    public void SparseBaselineEviction_ExtremeRttJitterBurstLossReordering_ConvergesBitExactly()
    {
        NetComponentRegistry registry = CreateTransformRegistry();
        var options = new NetConditionerOptions
        {
            LatencyMs = 125f,      // 250 ms RTT
            JitterMs = 20f,        // 40 ms RTT jitter
            PacketLoss = 0.20f,    // 20% packet loss
            ReorderChance = 0.25f, // 25% packet reordering
            Seed = 4242,
        };

        using var serverWorld = new EntityWorld(maxEntities: 128);
        using var clientWorld = new EntityWorld(maxEntities: 128);
        using var fastClientWorld = new EntityWorld(maxEntities: 128);
        var serverMgr = new ReplicationManager(
            ReplicationRole.Server,
            registry,
            maxNetEntities: 64,
            maxLocalEntities: 128,
            maxConnections: 4,
            maxPacketsPerTick: 2,
            baselineRingDepth: 4, // K=4 sparse baselines so fast client evicts slow client's older baselines
            maxInScopePerConnection: 64);

        var clientMgr = new ReplicationManager(
            ReplicationRole.Client,
            registry,
            maxNetEntities: 64,
            maxLocalEntities: 128,
            maxConnections: 1,
            maxPacketsPerTick: 2,
            baselineRingDepth: 4,
            maxInScopePerConnection: 64);

        var fastClientMgr = new ReplicationManager(
            ReplicationRole.Client,
            registry,
            maxNetEntities: 64,
            maxLocalEntities: 128,
            maxConnections: 1,
            maxPacketsPerTick: 2,
            baselineRingDepth: 4,
            maxInScopePerConnection: 64);

        (InProcessNetTransport serverTransport, InProcessNetTransport clientTransport) =
            InProcessNetTransport.CreatePair(serverToClientOptions: options, clientToServerOptions: options);
        using InProcessNetTransport fastClientTransport = serverTransport.AttachClient();
        using var _st = serverTransport;
        using var _ct = clientTransport;

        var serverTf = serverWorld.Table<NetTransform3D>();
        var entities = new EntityId[16];
        var netIds = new NetEntityId[16];
        for (int i = 0; i < entities.Length; i++)
        {
            Entity e = serverWorld.Spawn();
            entities[i] = e.Id;
            serverTf.Set(e.Id, new NetTransform3D(new Vector3(i * 1.5f, 0f, i * -1.0f), Quaternion.Identity));
            netIds[i] = serverMgr.Replicate(e.Id);
        }

        const double dt = 1.0 / 30.0;
        uint tick = 1;

        // Phase 1: 120 ticks (4 seconds) under 250ms RTT + 40ms jitter + 20% loss + 25% reordering + burst blackouts.
        for (int i = 0; i < 120; i++, tick++)
        {
            // Inject real periodic 100% burst-loss windows (ticks 30..38 and 70..78) via NetConditioner.UpdateOptions.
            float targetLoss = ((i >= 30 && i <= 38) || (i >= 70 && i <= 78)) ? 1.0f : 0.20f;
            if (options.PacketLoss != targetLoss)
            {
                options.PacketLoss = targetLoss;
                serverTransport.InboundConditioner!.UpdateOptions(options);
                clientTransport.InboundConditioner!.UpdateOptions(options);
            }

            for (int e = 0; e < entities.Length; e++)
            {
                float x = (e * 1.5f) + (i * 0.4f);
                float z = (e * -1.0f) + MathF.Sin(i * 0.2f + e) * 3.0f;
                serverTf.Set(entities[e], new NetTransform3D(new Vector3(x, 0f, z), Quaternion.Identity));
            }

            serverTransport.AdvanceConditioner(dt);
            clientTransport.AdvanceConditioner(dt);
            serverMgr.ProcessTransportEvents(serverTransport, serverWorld);
            serverMgr.FlushTick(serverWorld, serverTransport, new NetTick(tick));
            clientMgr.ProcessTransportEvents(clientTransport, clientWorld);
            clientMgr.FlushTick(clientWorld, clientTransport, new NetTick(tick));
            fastClientMgr.ProcessTransportEvents(fastClientTransport, fastClientWorld);
            fastClientMgr.FlushTick(fastClientWorld, fastClientTransport, new NetTick(tick));
        }

        Assert.True(
            serverMgr.QualityMetrics.BaselineEvictionFallbackCount > 0,
            "Expected K=4 sparse baseline eviction fallbacks to fire under 250ms RTT + burst loss.");

        // Phase 2: Clear packet loss, jitter, reordering, and latency via UpdateOptions; let both clients converge bit-exactly.
        options.PacketLoss = 0f;
        options.ReorderChance = 0f;
        options.JitterMs = 0f;
        options.LatencyMs = 0f;
        serverTransport.InboundConditioner!.UpdateOptions(options);
        clientTransport.InboundConditioner!.UpdateOptions(options);

        for (int s = 0; s < 40; s++, tick++)
        {
            serverTransport.AdvanceConditioner(dt);
            clientTransport.AdvanceConditioner(dt);
            serverMgr.ProcessTransportEvents(serverTransport, serverWorld);
            serverMgr.FlushTick(serverWorld, serverTransport, new NetTick(tick));
            clientMgr.ProcessTransportEvents(clientTransport, clientWorld);
            clientMgr.FlushTick(clientWorld, clientTransport, new NetTick(tick));
            fastClientMgr.ProcessTransportEvents(fastClientTransport, fastClientWorld);
            fastClientMgr.FlushTick(fastClientWorld, fastClientTransport, new NetTick(tick));
        }

        // Quantize server transforms through NetTransform3DSerializer to verify bit-exact convergence on BOTH clients!
        var serializer = new NetTransform3DSerializer();
        var clientTf = clientWorld.Table<NetTransform3D>();
        var fastClientTf = fastClientWorld.Table<NetTransform3D>();

        Assert.Equal(entities.Length, clientMgr.EntityMap.Count);
        Assert.Equal(entities.Length, fastClientMgr.EntityMap.Count);
        for (int i = 0; i < entities.Length; i++)
        {
            NetTransform3D rawServer = serverTf.GetRef(entities[i]);
            serializer.Quantize(in rawServer, out NetTransform3D quantizedServer);

            Assert.True(clientMgr.EntityMap.TryGetEntity(netIds[i], out EntityId localEnt));
            Assert.True(clientWorld.IsAlive(localEnt));
            NetTransform3D actualClient = clientTf.GetRef(localEnt);
            Assert.Equal(quantizedServer.Position, actualClient.Position);
            Assert.Equal(quantizedServer.Rotation, actualClient.Rotation);

            Assert.True(fastClientMgr.EntityMap.TryGetEntity(netIds[i], out EntityId fastEnt));
            Assert.True(fastClientWorld.IsAlive(fastEnt));
            NetTransform3D actualFast = fastClientTf.GetRef(fastEnt);
            Assert.Equal(quantizedServer.Position, actualFast.Position);
            Assert.Equal(quantizedServer.Rotation, actualFast.Rotation);
        }
    }

    [Fact]
    public void MemoryBudget_NoCliffAcross64Vs65Connections_ScalesSmoothlyAndExplicitly()
    {
        NetComponentRegistry registry = CreateTransformRegistry();

        var mgr64 = new ReplicationManager(
            ReplicationRole.Server,
            registry,
            maxNetEntities: 5000,
            maxLocalEntities: 5000,
            maxConnections: 64,
            maxPacketsPerTick: 1,
            baselineRingDepth: 4,
            maxInScopePerConnection: 256);

        var mgr65 = new ReplicationManager(
            ReplicationRole.Server,
            registry,
            maxNetEntities: 5000,
            maxLocalEntities: 5000,
            maxConnections: 65,
            maxPacketsPerTick: 1,
            baselineRingDepth: 4,
            maxInScopePerConnection: 256);

        // Must scale smoothly and monotonically with NO 64->65 cliff.
        Assert.Equal(128, mgr64.SentPacketRingSize);
        Assert.Equal(4096, mgr64.SentRecordRingCapacity);
        Assert.Equal(128, mgr65.SentPacketRingSize);
        Assert.Equal(4096, mgr65.SentRecordRingCapacity);
        Assert.True(mgr65.EstimatedPreallocatedMemoryBytes > mgr64.EstimatedPreallocatedMemoryBytes);

        double ratio = (double)mgr65.EstimatedPreallocatedMemoryBytes / mgr64.EstimatedPreallocatedMemoryBytes;
        Assert.InRange(ratio, 1.0, 1.05);

        // Verify Arena Shooter 64x5k preallocated budget is well under 25 MB (no 85 MB cliff).
        Assert.True(
            mgr64.EstimatedPreallocatedMemoryBytes < 25L * 1024L * 1024L,
            $"64p x 5k memory budget should be < 25 MB, got {mgr64.EstimatedPreallocatedMemoryBytes / (1024.0 * 1024.0):F2} MB.");

        // Verify explicit ring sizing clamps minimums (>= 64, >= 1024) and rounds up to power-of-2.
        var mgrSmall = new ReplicationManager(
            ReplicationRole.Server,
            registry,
            maxNetEntities: 100,
            maxLocalEntities: 100,
            maxConnections: 8,
            maxPacketsPerTick: 1,
            baselineRingDepth: 4,
            maxInScopePerConnection: 64,
            sentPacketRingSize: 5,
            sentRecordRingCapacity: 100);

        Assert.Equal(64, mgrSmall.SentPacketRingSize);
        Assert.Equal(1024, mgrSmall.SentRecordRingCapacity);

        // Send and ack traffic through the minimum-ring manager to prove zero livelock and zero forced ring loss.
        using (var minServerWorld = new EntityWorld(maxEntities: 100))
        using (var minClientWorld = new EntityWorld(maxEntities: 100))
        {
            var minClientMgr = new ReplicationManager(
                ReplicationRole.Client,
                registry,
                maxNetEntities: 100,
                maxLocalEntities: 100,
                maxConnections: 1,
                maxPacketsPerTick: 1,
                baselineRingDepth: 4,
                maxInScopePerConnection: 64,
                sentPacketRingSize: 5,
                sentRecordRingCapacity: 100);
            (InProcessNetTransport minServerTransport, InProcessNetTransport minClientTransport) =
                InProcessNetTransport.CreatePair();
            using var _mst = minServerTransport;
            using var _mct = minClientTransport;

            var minTf = minServerWorld.Table<NetTransform3D>();
            var minEnts = new EntityId[32];
            for (int i = 0; i < minEnts.Length; i++)
            {
                Entity e = minServerWorld.Spawn();
                minEnts[i] = e.Id;
                minTf.Set(e.Id, new NetTransform3D(new Vector3(i, 0f, 0f), Quaternion.Identity));
                mgrSmall.Replicate(e.Id);
            }

            for (uint t = 1; t <= 40; t++)
            {
                for (int i = 0; i < minEnts.Length; i++)
                {
                    minTf.Set(minEnts[i], new NetTransform3D(new Vector3(i + (t * 0.25f), 0f, 0f), Quaternion.Identity));
                }

                mgrSmall.ProcessTransportEvents(minServerTransport, minServerWorld);
                mgrSmall.FlushTick(minServerWorld, minServerTransport, new NetTick(t));
                minClientMgr.ProcessTransportEvents(minClientTransport, minClientWorld);
                minClientMgr.FlushTick(minClientWorld, minClientTransport, new NetTick(t));
            }

            Assert.Equal(minEnts.Length, minClientMgr.EntityMap.Count);
            Assert.Equal(minEnts.Length, mgrSmall.QualityMetrics.SpawnAckCount);
            Assert.Equal(0L, mgrSmall.QualityMetrics.ForcedRingLossCount);
        }

        var mgrLarge = new ReplicationManager(
            ReplicationRole.Server,
            registry,
            maxNetEntities: 100,
            maxLocalEntities: 100,
            maxConnections: 8,
            maxPacketsPerTick: 1,
            baselineRingDepth: 4,
            maxInScopePerConnection: 64,
            sentPacketRingSize: 200,   // rounds up to 256
            sentRecordRingCapacity: 3000); // rounds up to 4096

        Assert.Equal(256, mgrLarge.SentPacketRingSize);
        Assert.Equal(4096, mgrLarge.SentRecordRingCapacity);
        Assert.True(mgrLarge.EstimatedPreallocatedMemoryBytes > mgrSmall.EstimatedPreallocatedMemoryBytes);
    }

    [Fact]
    public void QualityTelemetry_And_PredictionTelemetry_AccurateAndZeroAllocationSteadyState()
    {
        // Part 1: ReplicationQualityMetrics accuracy & 0 B steady-state.
        NetComponentRegistry registry = CreateTransformRegistry();
        using var serverWorld = new EntityWorld(maxEntities: 64);
        using var clientWorld = new EntityWorld(maxEntities: 64);

        var serverMgr = new ReplicationManager(
            ReplicationRole.Server,
            registry,
            maxNetEntities: 32,
            maxLocalEntities: 64,
            maxConnections: 2,
            maxPacketsPerTick: 2,
            baselineRingDepth: 4,
            maxInScopePerConnection: 32)
        {
            StarvationThresholdTicks = 2,
        };

        var clientMgr = new ReplicationManager(
            ReplicationRole.Client,
            registry,
            maxNetEntities: 32,
            maxLocalEntities: 64,
            maxConnections: 1,
            maxPacketsPerTick: 2,
            baselineRingDepth: 4,
            maxInScopePerConnection: 32);

        (InProcessNetTransport serverTransport, InProcessNetTransport clientTransport) =
            InProcessNetTransport.CreatePair();
        using var _st = serverTransport;
        using var _ct = clientTransport;

        var serverTf = serverWorld.Table<NetTransform3D>();
        var entities = new EntityId[4];
        for (int i = 0; i < entities.Length; i++)
        {
            Entity e = serverWorld.Spawn();
            entities[i] = e.Id;
            serverTf.Set(e.Id, new NetTransform3D(new Vector3(i * 2f, 0f, 0f), Quaternion.Identity));
            serverMgr.Replicate(e.Id);
        }

        uint tick = 1;
        for (int i = 0; i < 6; i++, tick++)
        {
            serverMgr.ProcessTransportEvents(serverTransport, serverWorld);
            serverMgr.FlushTick(serverWorld, serverTransport, new NetTick(tick));
            clientMgr.ProcessTransportEvents(clientTransport, clientWorld);
            clientMgr.FlushTick(clientWorld, clientTransport, new NetTick(tick));
        }

        ReplicationQualityMetrics afterSpawn = serverMgr.QualityMetrics;
        Assert.Equal(entities.Length, afterSpawn.SpawnAckCount);
        Assert.True(afterSpawn.TotalSpawnLatencyTicks >= 0);
        Assert.True(afterSpawn.MaxSpawnLatencyTicks >= 0);

        // Despawn 2 entities and verify DestroyAckCount.
        for (int i = 0; i < 2; i++)
        {
            serverMgr.StopReplicating(entities[i]);
            serverWorld.Despawn(entities[i]);
        }

        for (int i = 0; i < 6; i++, tick++)
        {
            serverMgr.ProcessTransportEvents(serverTransport, serverWorld);
            serverMgr.FlushTick(serverWorld, serverTransport, new NetTick(tick));
            clientMgr.ProcessTransportEvents(clientTransport, clientWorld);
            clientMgr.FlushTick(clientWorld, clientTransport, new NetTick(tick));
        }

        ReplicationQualityMetrics afterDestroy = serverMgr.QualityMetrics;
        Assert.Equal(2, afterDestroy.DestroyAckCount);
        Assert.True(afterDestroy.TotalDestroyLatencyTicks >= 0);

        // Verify ResetQualityMetrics clears all counters to 0.
        serverMgr.ResetQualityMetrics();
        ReplicationQualityMetrics resetQ = serverMgr.QualityMetrics;
        Assert.Equal(0, resetQ.SpawnAckCount);
        Assert.Equal(0, resetQ.DestroyAckCount);
        Assert.Equal(0, resetQ.StarvedObjectEvents);
        Assert.Equal(0, resetQ.BaselineEvictionFallbackCount);
        Assert.Equal(0, resetQ.ForcedRingLossCount);

        // Verify 0 B steady-state allocations on current thread when reading QualityMetrics and stepping replication.
        long allocBeforeRep = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++, tick++)
        {
            serverTf.Set(entities[2], new NetTransform3D(new Vector3(10f + i * 0.25f, 0f, 0f), Quaternion.Identity));
            serverMgr.ProcessTransportEvents(serverTransport, serverWorld);
            serverMgr.FlushTick(serverWorld, serverTransport, new NetTick(tick));
            clientMgr.ProcessTransportEvents(clientTransport, clientWorld);
            clientMgr.FlushTick(clientWorld, clientTransport, new NetTick(tick));
            _ = serverMgr.QualityMetrics;
        }
        long allocDeltaRep = GC.GetAllocatedBytesForCurrentThread() - allocBeforeRep;
        Assert.Equal(0L, allocDeltaRep);

        // Part 2: PredictionController telemetry accuracy & 0 B steady-state.
        var sim = new TestLinearSim();
        var pred = new PredictionController<float, Vector3>(sim, fixedDeltaTime: 1f / 60f, capacity: 64);
        var initialPos = Vector3.Zero;
        pred.Initialize(new NetTick(1), in initialPos);

        // Warmup JIT paths.
        float moveOne = 1f;
        pred.PredictTick(new NetTick(2), in moveOne);
        var mispredState = new Vector3(0.5f, 0f, 0f);
        Assert.True(pred.Reconcile(new NetTick(2), in mispredState));
        pred.ResetTelemetry();
        Assert.Equal(0, pred.MispredictionCount);
        Assert.Equal(0f, pred.LastCorrectionMagnitude);
        Assert.Equal(0f, pred.MaxCorrectionMagnitude);
        Assert.Equal(0.0, pred.TotalCorrectionMagnitude);

        long allocBeforePred = GC.GetAllocatedBytesForCurrentThread();
        for (uint t = 3; t <= 12; t++)
        {
            pred.PredictTick(new NetTick(t), in moveOne);
            if (t == 6)
            {
                // Inject a 0.25 m server correction.
                Assert.True(pred.TryGetPredictedState(new NetTick(t), out Vector3 predicted));
                var corrected = new Vector3(predicted.X + 0.25f, 0f, 0f);
                Assert.True(pred.Reconcile(new NetTick(t), in corrected));
            }
            else if (t == 10)
            {
                // Inject a 0.75 m server correction.
                Assert.True(pred.TryGetPredictedState(new NetTick(t), out Vector3 predicted));
                var corrected = new Vector3(predicted.X + 0.75f, 0f, 0f);
                Assert.True(pred.Reconcile(new NetTick(t), in corrected));
            }
        }
        long allocDeltaPred = GC.GetAllocatedBytesForCurrentThread() - allocBeforePred;

        Assert.Equal(0L, allocDeltaPred);
        Assert.Equal(2, pred.MispredictionCount);
        Assert.InRange(pred.LastCorrectionMagnitude, 0.74f, 0.76f);
        Assert.InRange(pred.MaxCorrectionMagnitude, 0.74f, 0.76f);
        Assert.InRange(pred.TotalCorrectionMagnitude, 0.99, 1.01);
    }

    private sealed class TestLinearSim : IPredictedSimulation<float, Vector3>
    {
        public void Step(in Vector3 currentState, in float input, float fixedDeltaTime, out Vector3 nextState)
        {
            nextState = new Vector3(currentState.X + (input * fixedDeltaTime), currentState.Y, currentState.Z);
        }

        public void QuantizeState(in Vector3 state, out Vector3 quantized)
        {
            quantized = state;
        }

        public bool AreStatesWithinTolerance(
            in Vector3 predicted,
            in Vector3 authoritative,
            out Vector3 positionError,
            out Quaternion rotationError)
        {
            positionError = predicted - authoritative;
            rotationError = Quaternion.Identity;
            return positionError.LengthSquared() < 1e-6f;
        }
    }

    private sealed class FuzzTransport(int capacity) : INetTransport
    {
        private readonly PacketBufferPool _pool = new(capacity: capacity, bufferSize: 2048);
        private readonly Queue<NetTransportEvent> _events = new(capacity);

        public bool IsServer => false;
        public PacketBufferPool BufferPool => _pool;

        public void EnqueueMalformed(NetConnectionId connectionId, ReadOnlySpan<byte> payload)
        {
            if (!_pool.TryRent(out PacketBuffer pkt))
            {
                return;
            }

            int copyLen = Math.Min(payload.Length, pkt.Capacity);
            payload.Slice(0, copyLen).CopyTo(pkt.BufferSpan);
            _events.Enqueue(new NetTransportEvent(NetTransportEventKind.Data, connectionId, NetChannelKind.Unreliable, pkt.WithLength(copyLen)));
        }

        public bool TryPollEvent(out NetTransportEvent transportEvent)
        {
            if (_events.Count > 0)
            {
                transportEvent = _events.Dequeue();
                return true;
            }

            transportEvent = default;
            return false;
        }

        public bool TrySend(NetConnectionId connectionId, NetChannelKind channel, ReadOnlySpan<byte> payload)
        {
            _ = connectionId;
            _ = channel;
            _ = payload;
            return true;
        }

        public void Disconnect(NetConnectionId connectionId)
        {
            _ = connectionId;
        }

        public void Dispose()
        {
            while (_events.Count > 0)
            {
                _events.Dequeue().Packet.Release();
            }

            _pool.Dispose();
        }
    }

    private sealed class PacketCaptureTransport : INetTransport
    {
        private readonly List<byte[]> _capturedServerPackets;
        private readonly PacketBufferPool _pool = new(capacity: 64, bufferSize: 2048);
        private readonly Queue<NetTransportEvent> _serverEvents = new(32);
        private readonly ClientEndpoint _client;

        public PacketCaptureTransport(List<byte[]> capturedServerPackets)
        {
            _capturedServerPackets = capturedServerPackets;
            _client = new ClientEndpoint(this);
        }

        public bool IsServer => true;
        public PacketBufferPool BufferPool => _pool;
        public INetTransport ClientSide => _client;

        public void EnqueueServerConnect(NetConnectionId cid)
        {
            _serverEvents.Enqueue(new NetTransportEvent(NetTransportEventKind.Connected, cid, NetChannelKind.Control));
            _client.EnqueueEvent(new NetTransportEvent(NetTransportEventKind.Connected, new NetConnectionId(1), NetChannelKind.Control));
        }

        public bool TryPollEvent(out NetTransportEvent transportEvent)
        {
            if (_serverEvents.Count > 0)
            {
                transportEvent = _serverEvents.Dequeue();
                return true;
            }

            transportEvent = default;
            return false;
        }

        public bool TrySend(NetConnectionId connectionId, NetChannelKind channel, ReadOnlySpan<byte> payload)
        {
            _ = connectionId;
            _capturedServerPackets.Add(payload.ToArray());
            if (_pool.TryRent(out PacketBuffer pkt))
            {
                payload.CopyTo(pkt.BufferSpan);
                _client.EnqueueEvent(new NetTransportEvent(NetTransportEventKind.Data, new NetConnectionId(1), channel, pkt.WithLength(payload.Length)));
            }
            return true;
        }

        public void Disconnect(NetConnectionId connectionId) => _ = connectionId;

        private void EnqueueToServer(NetChannelKind channel, ReadOnlySpan<byte> payload)
        {
            if (_pool.TryRent(out PacketBuffer pkt))
            {
                payload.CopyTo(pkt.BufferSpan);
                _serverEvents.Enqueue(new NetTransportEvent(NetTransportEventKind.Data, new NetConnectionId(1), channel, pkt.WithLength(payload.Length)));
            }
        }

        public void Dispose()
        {
            while (_serverEvents.Count > 0)
            {
                NetTransportEvent ev = _serverEvents.Dequeue();
                if (ev.Kind == NetTransportEventKind.Data)
                {
                    ev.Packet.Release();
                }
            }
            _client.Dispose();
            _pool.Dispose();
        }

        private sealed class ClientEndpoint(PacketCaptureTransport owner) : INetTransport
        {
            private readonly Queue<NetTransportEvent> _events = new(32);

            public bool IsServer => false;
            public PacketBufferPool BufferPool => owner._pool;

            public void EnqueueEvent(NetTransportEvent ev) => _events.Enqueue(ev);

            public bool TryPollEvent(out NetTransportEvent transportEvent)
            {
                if (_events.Count > 0)
                {
                    transportEvent = _events.Dequeue();
                    return true;
                }

                transportEvent = default;
                return false;
            }

            public bool TrySend(NetConnectionId connectionId, NetChannelKind channel, ReadOnlySpan<byte> payload)
            {
                _ = connectionId;
                owner.EnqueueToServer(channel, payload);
                return true;
            }

            public void Disconnect(NetConnectionId connectionId) => _ = connectionId;

            public void Drain()
            {
                while (_events.Count > 0)
                {
                    NetTransportEvent ev = _events.Dequeue();
                    if (ev.Kind == NetTransportEventKind.Data)
                    {
                        ev.Packet.Release();
                    }
                }
            }

            public void Dispose() => Drain();
        }
    }
}
