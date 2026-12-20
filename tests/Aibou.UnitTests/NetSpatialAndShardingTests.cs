using System.Numerics;
using Aibou.Networking;
using Aibou.Networking.Sharding;
using Aibou.World;
using Aibou.World.Networking;
using Xunit;

namespace Aibou.UnitTests;

/// <summary>
/// Unit and ADR-0010 exit tests for Networking Wave 4 (spatial interest, hysteresis, priority accumulator, sparse shared K-baselines, poll frequencies, threaded transport pump, and MMO multi-server sharding).
/// </summary>
[Collection("AllocationGate")]
public sealed class NetSpatialAndShardingTests
{
    [Fact]
    public void Capacity_Gateway_FiltersAllStatesBeyond4096()
    {
        var directory = new ShardDirectory();
        var shard = new ShardNode(new ShardBounds(new ShardId(1), 0, 100, 0, 100, 5), directory);
        var gateway = new ShardGateway("gw", directory);
        gateway.RegisterShard(shard);
        var player = new NetEntityId(1, 1);
        shard.SpawnAuthoritativeEntity(player, 5, 0, 5);
        Assert.True(gateway.ConnectClient(new NetConnectionId(1), 1, player, 5));
        var view = new ShardEntityState[2];
        Assert.Equal(1, gateway.BuildMergedView(1, view));
        for (int i = 2; i <= 4096; i++)
        {
            shard.SpawnAuthoritativeEntity(new NetEntityId(i, 1), 50, 0, 50);
        }
        var last = new NetEntityId(4097, 1);
        shard.SpawnAuthoritativeEntity(last, 6, 0, 5);
        Assert.Equal(2, gateway.BuildMergedView(1, view));
        Assert.Contains(view, state => state.NetId == last);
        Assert.Throws<ArgumentException>(() => gateway.BuildMergedView(1, view.AsSpan(0, 1)));
        Assert.Throws<ArgumentException>(() => shard.CopyTrackedStates(view));
        long before = GC.GetAllocatedBytesForCurrentThread();
        int count = gateway.BuildMergedView(1, view);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(2, count);
        Assert.Equal(0L, allocated);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Capacity_SeventeenthNeighbor_ReachesGatewayAndBorderProxy(bool gatewayView)
    {
        var directory = new ShardDirectory();
        var primary = new ShardNode(new ShardBounds(new ShardId(1), 0, 10, 0, 10, 30), directory);
        var player = new NetEntityId(1, 1);
        primary.SpawnAuthoritativeEntity(player, 9, 0, 5);
        for (ushort i = 2; i <= 17; i++)
        {
            directory.RegisterShardBounds(new ShardBounds(new ShardId(i), i + 8, i + 9, 0, 10, 30));
        }
        var last = new ShardNode(new ShardBounds(new ShardId(18), 26, 27, 0, 10, 30), directory);
        if (gatewayView)
        {
            var npc = new NetEntityId(2, 1);
            last.SpawnAuthoritativeEntity(npc, 26, 0, 5);
            var gateway = new ShardGateway("gw", directory);
            gateway.RegisterShard(primary);
            gateway.RegisterShard(last);
            Assert.True(gateway.ConnectClient(new NetConnectionId(1), 1, player, 30));
            var view = new ShardEntityState[2];
            Assert.Equal(2, gateway.BuildMergedView(1, view));
            Assert.Contains(view, state => state.NetId == npc);
            Assert.Throws<ArgumentException>(() => directory.FindBorderNeighborShards(9, 5, primary.ShardId, new ShardId[16]));
            return;
        }

        var (sender, receiver) = InProcessNetTransport.CreatePair(poolCapacity: 8);
        using var sendLink = sender;
        using var receiveLink = receiver;
        primary.AddPeerLink(last.ShardId, sender, new NetConnectionId(1));
        last.AddPeerLink(primary.ShardId, receiver, new NetConnectionId(1));
        primary.StepTick(new NetTick(1));
        last.StepTick(new NetTick(1));
        Assert.Equal(ShardEntityRole.BorderProxy, last.GetEntityRole(player));
    }

    private static NetComponentRegistry CreateTransformRegistry()
    {
        var registry = new NetComponentRegistry();
        registry.Register<NetTransform3D>(new NetTransform3DSerializer());
        return registry;
    }

    [Fact]
    public void SpatialInterestGrid_ConfigurableBucketCount_RoundsToPowerOfTwoAndHandlesHashCollisions()
    {
        var defaultGrid = new SpatialInterestGrid(maxObjects: 64);
        Assert.Equal(SpatialInterestGrid.DefaultBucketCount, defaultGrid.BucketCount);

        var arenaGrid = new SpatialInterestGrid(maxObjects: 64, cellSize: 32f, bucketCount: 4096);
        Assert.Equal(4096, arenaGrid.BucketCount);

        var roundedGrid = new SpatialInterestGrid(maxObjects: 64, cellSize: 32f, bucketCount: 100);
        Assert.Equal(128, roundedGrid.BucketCount);

        // Even with the minimum 16 buckets (heavy hash collisions across distant cells),
        // exact (cx, cz) cell filtering guarantees zero false positives.
        var tinyGrid = new SpatialInterestGrid(maxObjects: 128, cellSize: 16f, bucketCount: 1);
        Assert.Equal(SpatialInterestGrid.MinBucketCount, tinyGrid.BucketCount);

        for (int i = 0; i < 128; i++)
        {
            tinyGrid.UpdatePosition(i, i * 25f, (i % 7) * 30f);
        }

        Span<int> hits = stackalloc int[128];
        int count = tinyGrid.QueryRadius(0f, 0f, 20f, hits);
        Assert.Equal(1, count);
        Assert.Equal(0, hits[0]);
    }

    [Fact]
    public void SpatialInterestGrid_10000Movers_AccurateRadiusQuery_AndZeroSteadyStateAllocations()
    {
        const int objectCount = 10_000;
        var grid = new SpatialInterestGrid(maxObjects: objectCount, cellSize: 32f);
        var xs = new float[objectCount];
        var zs = new float[objectCount];
        var rng = new Random(4242);

        for (int i = 0; i < objectCount; i++)
        {
            xs[i] = (float)((rng.NextDouble() * 4000.0) - 2000.0);
            zs[i] = (float)((rng.NextDouble() * 4000.0) - 2000.0);
            grid.UpdatePosition(i, xs[i], zs[i]);
        }

        Assert.Equal(objectCount, grid.Count);

        // Move all 10,000 objects and verify QueryRadius matches brute-force exact set.
        for (int i = 0; i < objectCount; i++)
        {
            xs[i] += (float)((rng.NextDouble() * 20.0) - 10.0);
            zs[i] += (float)((rng.NextDouble() * 20.0) - 10.0);
            grid.UpdatePosition(i, xs[i], zs[i]);
        }

        const float qx = -125f;
        const float qz = 340f;
        const float radius = 150f;
        const float radiusSq = radius * radius;

        var results = new int[objectCount];
        int found = grid.QueryRadius(qx, qz, radius, results);

        var expected = new HashSet<int>();
        for (int i = 0; i < objectCount; i++)
        {
            float dx = xs[i] - qx;
            float dz = zs[i] - qz;
            if ((dx * dx) + (dz * dz) <= radiusSq)
            {
                expected.Add(i);
            }
        }

        Assert.Equal(expected.Count, found);
        for (int i = 0; i < found; i++)
        {
            Assert.Contains(results[i], expected);
        }

        // Steady-state 0 B allocation check across updates + radius queries.
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int step = 0; step < 3; step++)
        {
            for (int i = 0; i < objectCount; i++)
            {
                xs[i] += 0.5f;
                zs[i] -= 0.25f;
                grid.UpdatePosition(i, xs[i], zs[i]);
            }

            _ = grid.QueryRadius(qx, qz, radius, results);
        }

        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, allocAfter - allocBefore);
    }

    [Fact]
    public void SpatialInterestFilter_BorderOscillation_HysteresisPreventsFlicker()
    {
        var grid = new SpatialInterestGrid(maxObjects: 64, cellSize: 16f);
        var filter = new SpatialInterestFilter(grid, maxConnections: 4, maxTrackedPerConnection: 32, frameCountBeforeCulling: 4);
        var view = new NetConnectionView(new NetConnectionId(1), viewX: 0f, viewZ: 0f, viewRadius: 50f);

        // Object starts inside radius (x = 48).
        filter.AdvanceWriteFrame(0);
        grid.UpdatePosition(0, 48f, 0f);
        Assert.True(filter.EvaluateRelevancy(0, in view, 0, NetInterestPolicy.Spatial, NetConnectionId.Invalid, uint.MaxValue));

        // Oscillate outside (x = 52) for 3 frames then back inside (x = 49): should NEVER cull.
        for (int frame = 0; frame < 3; frame++)
        {
            filter.AdvanceWriteFrame(0);
            grid.UpdatePosition(0, 52f, 0f);
            Assert.True(filter.EvaluateRelevancy(0, in view, 0, NetInterestPolicy.Spatial, NetConnectionId.Invalid, uint.MaxValue));
        }

        filter.AdvanceWriteFrame(0);
        grid.UpdatePosition(0, 49f, 0f);
        Assert.True(filter.EvaluateRelevancy(0, in view, 0, NetInterestPolicy.Spatial, NetConnectionId.Invalid, uint.MaxValue));

        // Now move permanently out of range: remains relevant for 4 grace frames, then culls on the 5th.
        grid.UpdatePosition(0, 80f, 0f);
        for (int grace = 0; grace < 4; grace++)
        {
            filter.AdvanceWriteFrame(0);
            Assert.True(filter.EvaluateRelevancy(0, in view, 0, NetInterestPolicy.Spatial, NetConnectionId.Invalid, uint.MaxValue));
        }

        filter.AdvanceWriteFrame(0);
        Assert.False(filter.EvaluateRelevancy(0, in view, 0, NetInterestPolicy.Spatial, NetConnectionId.Invalid, uint.MaxValue));
    }

    [Fact]
    public void NetPriorityAccumulator_AntiStarvation_AndBitBudgetedSerializationRespectsByteCap()
    {
        // 1. Anti-starvation check: low-priority object (0.2) eventually overtakes high-priority object (1.0) that gets reset on send.
        var acc = new NetPriorityAccumulator(maxConnections: 2, maxTrackedPerConnection: 16);
        int[] candidates = [0, 1];
        int[] selected = new int[1];
        bool lowPriorityWasSent = false;

        for (int tick = 0; tick < 12; tick++)
        {
            acc.Accumulate(0, 0, 1.0f, 1f, 1000f, isOwner: false);
            acc.Accumulate(0, 1, 0.2f, 1f, 1000f, isOwner: false);
            int count = acc.SelectTopK(0, candidates, selected, 1);
            Assert.Equal(1, count);
            acc.ResetPriority(0, selected[0]);
            if (selected[0] == 1)
            {
                lowPriorityWasSent = true;
            }
        }

        Assert.True(lowPriorityWasSent, "Low-priority object must not starve when higher-priority objects reset on send.");

        // 2. Bit-budgeted serialization respects byte cap.
        NetComponentRegistry registry = CreateTransformRegistry();
        using var serverWorld = new EntityWorld();
        using var clientWorld = new EntityWorld();
        var serverMgr = new ReplicationManager(ReplicationRole.Server, registry, maxNetEntities: 64, maxLocalEntities: 256, maxConnections: 2);
        var clientMgr = new ReplicationManager(ReplicationRole.Client, registry, maxNetEntities: 64, maxLocalEntities: 256, maxConnections: 1);
        serverMgr.PriorityAccumulator = new NetPriorityAccumulator(maxConnections: 2, maxTrackedPerConnection: 64);

        (InProcessNetTransport serverTransport, InProcessNetTransport clientTransport) = InProcessNetTransport.CreatePair();
        using var _s = serverTransport;
        using var _c = clientTransport;
        serverMgr.ProcessTransportEvents(serverTransport, serverWorld);
        clientMgr.ProcessTransportEvents(clientTransport, clientWorld);

        // Cap per-tick budget to 96 bytes (768 bits) while spawning 20 entities.
        const int budgetBytes = 96;
        serverMgr.SetConnectionBitBudget(new NetConnectionId(1), budgetBytes * 8);

        for (int i = 0; i < 20; i++)
        {
            Entity e = serverWorld.Spawn();
            serverWorld.Table<NetTransform3D>().Set(e.Id, new NetTransform3D(new Vector3(i * 2f, 0f, 0f), Quaternion.Identity));
            serverMgr.Replicate(e.Id);
        }

        long bytesBefore = serverMgr.TotalBytesSent;
        serverMgr.FlushTick(serverWorld, serverTransport, new NetTick(1));
        long bytesThisTick = serverMgr.TotalBytesSent - bytesBefore;

        Assert.True(bytesThisTick > 0, "Expected at least one packet to be emitted within bit budget.");
        Assert.True(bytesThisTick <= budgetBytes, $"Expected emitted bytes ({bytesThisTick}) <= budget ({budgetBytes}).");
    }

    [Fact]
    public void SparseKBaselineStore_1000ConnectionsBy10000Entities_StaysSparse_AndFallsBackToDefaultOnEviction()
    {
        // 1. 1,000 connections x 10,000 entities must remain sparse (no dense 10M baseline array).
        NetComponentRegistry registry = CreateTransformRegistry();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        long memBefore = GC.GetAllocatedBytesForCurrentThread();

        var mmoServer = new ReplicationManager(
            ReplicationRole.Server,
            registry,
            maxNetEntities: 10_000,
            maxLocalEntities: 16_384,
            maxConnections: 1_000,
            maxPacketsPerTick: 2,
            baselineRingDepth: 4,
            maxInScopePerConnection: 128);

        long memAfter = GC.GetAllocatedBytesForCurrentThread();
        long deltaBytes = memAfter - memBefore;

        // Dense 1,000 x 10,000 NetTransform3D baselines would exceed 400+ MB; sparse K=4 + 128 in-scope stays well under 180 MB.
        Assert.Equal(4, mmoServer.BaselineRingDepth);
        Assert.Equal(128, mmoServer.MaxInScopePerConnection);
        Assert.True(deltaBytes < 180L * 1024L * 1024L, $"Sparse MMO manager allocated {deltaBytes / (1024 * 1024)} MB, expected sparse memory footprint.");

        // 2. Eviction fallback to default-state baseline when shared K-baseline ring wraps past client's acked version.
        using var serverWorld = new EntityWorld();
        using var clientWorld = new EntityWorld();
        var serverMgr = new ReplicationManager(
            ReplicationRole.Server,
            registry,
            maxNetEntities: 16,
            maxLocalEntities: 64,
            maxConnections: 2,
            maxPacketsPerTick: 4,
            baselineRingDepth: 2,
            maxInScopePerConnection: 16);
        var clientMgr = new ReplicationManager(
            ReplicationRole.Client,
            registry,
            maxNetEntities: 16,
            maxLocalEntities: 64,
            maxConnections: 1,
            maxPacketsPerTick: 4,
            baselineRingDepth: 2,
            maxInScopePerConnection: 16);

        (InProcessNetTransport serverTransport, InProcessNetTransport clientTransport) = InProcessNetTransport.CreatePair();
        using var _s = serverTransport;
        using var _c = clientTransport;
        serverMgr.ProcessTransportEvents(serverTransport, serverWorld);
        clientMgr.ProcessTransportEvents(clientTransport, clientWorld);

        Entity entity = serverWorld.Spawn();
        serverWorld.Table<NetTransform3D>().Set(entity.Id, new NetTransform3D(new Vector3(1f, 0f, 0f), Quaternion.Identity));
        NetEntityId netId = serverMgr.Replicate(entity.Id);

        // Initial create + ack establishes baseline version 1 for client.
        uint tick = 1;
        for (int i = 0; i < 4; i++)
        {
            serverMgr.FlushTick(serverWorld, serverTransport, new NetTick(tick));
            clientMgr.ProcessTransportEvents(clientTransport, clientWorld);
            clientMgr.FlushTick(clientWorld, clientTransport, new NetTick(tick));
            serverMgr.ProcessTransportEvents(serverTransport, serverWorld);
            tick++;
        }

        // Advance entity version 5 times (exceeding K = 2 ring depth) without delivering to client, evicting client's baseline.
        for (int v = 2; v <= 6; v++)
        {
            serverWorld.Table<NetTransform3D>().Set(entity.Id, new NetTransform3D(new Vector3(v * 10f, 0f, 0f), Quaternion.Identity));
            serverMgr.PollWorld(serverWorld, new NetTick(tick++));
        }

        // Now flush and converge client: eviction fallback must trigger and client must converge to x = 60.
        for (int i = 0; i < 6; i++)
        {
            serverMgr.FlushTick(serverWorld, serverTransport, new NetTick(tick));
            clientMgr.ProcessTransportEvents(clientTransport, clientWorld);
            clientMgr.FlushTick(clientWorld, clientTransport, new NetTick(tick));
            serverMgr.ProcessTransportEvents(serverTransport, serverWorld);
            tick++;
        }

        Assert.True(serverMgr.BaselineEvictionFallbackCount > 0, "Expected shared K-baseline ring eviction fallback to trigger.");
        Assert.True(clientMgr.EntityMap.TryGetEntity(netId, out EntityId clientEntity));
        NetTransform3D replicated = clientWorld.Table<NetTransform3D>().GetRef(clientEntity);
        Assert.InRange(replicated.Position.X, 59.9f, 60.1f);
    }

    [Fact]
    public void PollFrequencyClasses_StaticPropPolledOnlyEveryNTicks()
    {
        NetComponentRegistry registry = CreateTransformRegistry();
        using var serverWorld = new EntityWorld();
        using var clientWorld = new EntityWorld();
        var serverMgr = new ReplicationManager(ReplicationRole.Server, registry, maxNetEntities: 16, maxLocalEntities: 64, maxConnections: 2);
        var clientMgr = new ReplicationManager(ReplicationRole.Client, registry, maxNetEntities: 16, maxLocalEntities: 64, maxConnections: 1);

        (InProcessNetTransport serverTransport, InProcessNetTransport clientTransport) = InProcessNetTransport.CreatePair();
        using var _s = serverTransport;
        using var _c = clientTransport;
        serverMgr.ProcessTransportEvents(serverTransport, serverWorld);
        clientMgr.ProcessTransportEvents(clientTransport, clientWorld);

        Entity prop = serverWorld.Spawn();
        serverWorld.Table<NetTransform3D>().Set(prop.Id, new NetTransform3D(new Vector3(5f, 0f, 0f), Quaternion.Identity));
        NetEntityId netId = serverMgr.Replicate(prop.Id);
        serverMgr.SetPollFrequency(netId, 10);

        // Tick 1: initial poll + create.
        serverMgr.FlushTick(serverWorld, serverTransport, new NetTick(1));
        clientMgr.ProcessTransportEvents(clientTransport, clientWorld);
        clientMgr.FlushTick(clientWorld, clientTransport, new NetTick(1));
        serverMgr.ProcessTransportEvents(serverTransport, serverWorld);

        // Tick 2: mutate prop. Should NOT be polled until tick 11.
        serverWorld.Table<NetTransform3D>().Set(prop.Id, new NetTransform3D(new Vector3(99f, 0f, 0f), Quaternion.Identity));
        for (uint t = 2; t <= 10; t++)
        {
            serverMgr.FlushTick(serverWorld, serverTransport, new NetTick(t));
            clientMgr.ProcessTransportEvents(clientTransport, clientWorld);
            clientMgr.FlushTick(clientWorld, clientTransport, new NetTick(t));
            serverMgr.ProcessTransportEvents(serverTransport, serverWorld);
        }

        Assert.True(clientMgr.EntityMap.TryGetEntity(netId, out EntityId clientProp));
        NetTransform3D beforePoll = clientWorld.Table<NetTransform3D>().GetRef(clientProp);
        Assert.InRange(beforePoll.Position.X, 4.9f, 5.1f);

        // Tick 11: poll interval elapsed; update replicates to client.
        for (uint t = 11; t <= 13; t++)
        {
            serverMgr.FlushTick(serverWorld, serverTransport, new NetTick(t));
            clientMgr.ProcessTransportEvents(clientTransport, clientWorld);
            clientMgr.FlushTick(clientWorld, clientTransport, new NetTick(t));
            serverMgr.ProcessTransportEvents(serverTransport, serverWorld);
        }

        NetTransform3D afterPoll = clientWorld.Table<NetTransform3D>().GetRef(clientProp);
        Assert.InRange(afterPoll.Position.X, 98.9f, 99.1f);
    }

    [Fact]
    public void ThreadedTransportPump_DesktopDecorator_RelaysPacketsCleanly()
    {
        (InProcessNetTransport rawServer, InProcessNetTransport rawClient) = InProcessNetTransport.CreatePair();
        using var serverPump = new ThreadedTransportPump(rawServer);
        using var clientPump = new ThreadedTransportPump(rawClient);

        byte[] payload = [1, 2, 3, 4, 5, 6, 7, 8];
        Assert.True(clientPump.TrySend(new NetConnectionId(1), NetChannelKind.Unreliable, payload));

        bool receivedData = false;
        DateTime deadline = DateTime.UtcNow.AddSeconds(2);
        while (!receivedData && DateTime.UtcNow < deadline)
        {
            while (serverPump.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Data)
                {
                    Assert.Equal(payload, ev.Packet.Payload.ToArray());
                    ev.Packet.Release();
                    receivedData = true;
                }
            }

            if (!receivedData)
            {
                Thread.Sleep(2);
            }
        }

        Assert.True(receivedData, "ThreadedTransportPump should relay packet data cleanly.");
    }

    [Fact]
    public void Sharding_ExitTest1_PingPong1000Times_Under10PercentLoss_StrictlyOneAuthorityEveryTick()
    {
        var directory = new ShardDirectory();
        var shard1 = new ShardNode(new ShardBounds(new ShardId(1), 0f, 100f, -100f, 100f, 20f), directory, transferTimeoutTicks: 2);
        var shard2 = new ShardNode(new ShardBounds(new ShardId(2), 100f, 200f, -100f, 100f, 20f), directory, transferTimeoutTicks: 2);

        var loss12 = new NetConditionerOptions { PacketLoss = 0.10f, LatencyMs = 5f, Seed = 1337 };
        var loss21 = new NetConditionerOptions { PacketLoss = 0.10f, LatencyMs = 5f, Seed = 7331 };
        (InProcessNetTransport t1, InProcessNetTransport t2) = InProcessNetTransport.CreatePair(loss12, loss21);
        using var _t1 = t1;
        using var _t2 = t2;

        shard1.AddPeerLink(shard2.ShardId, t1, new NetConnectionId(1));
        shard2.AddPeerLink(shard1.ShardId, t2, new NetConnectionId(1));

        var entityId = new NetEntityId(42, 1);
        shard1.SpawnAuthoritativeEntity(entityId, 95f, 0f, 0f);

        uint tick = 1;
        const double dt = 1.0 / 60.0;
        uint lastEpoch = 1u;
        int completedCrossings = 0;
        ShardId targetShard = shard2.ShardId;

        while (completedCrossings < 1000)
        {
            ShardNode currentAuth = shard1.IsEffectiveAuthority(entityId) ? shard1 : shard2;
            ShardNode nonAuth = currentAuth == shard1 ? shard2 : shard1;

            // Non-authority must reject MoveEntity.
            Assert.False(nonAuth.MoveEntity(entityId, 150f, 0f, 0f, new NetTick(tick)));

            if (currentAuth.GetEntityRole(entityId) == ShardEntityRole.Authoritative)
            {
                if (currentAuth.ShardId == targetShard)
                {
                    completedCrossings++;
                    targetShard = targetShard == shard2.ShardId ? shard1.ShardId : shard2.ShardId;
                }

                float nextX = targetShard == shard2.ShardId ? 105f : 95f;
                Assert.True(currentAuth.MoveEntity(entityId, nextX, 0f, 0f, new NetTick(tick)));
            }

            t1.AdvanceConditioner(dt);
            t2.AdvanceConditioner(dt);
            shard1.StepTick(new NetTick(tick));
            shard2.StepTick(new NetTick(tick));

            // ADR-0010 Exit Test 1 invariant: EVERY tick has strictly 1 effective authority AND never 2 local Authoritative roles.
            int authCount = (shard1.IsEffectiveAuthority(entityId) ? 1 : 0) +
                            (shard2.IsEffectiveAuthority(entityId) ? 1 : 0);
            Assert.Equal(1, authCount);

            int localAuthRoles = (shard1.GetEntityRole(entityId) == ShardEntityRole.Authoritative ? 1 : 0) +
                                 (shard2.GetEntityRole(entityId) == ShardEntityRole.Authoritative ? 1 : 0);
            Assert.True(localAuthRoles <= 1, "Two shards must never simultaneously hold Authoritative role.");

            Assert.True(directory.TryGetLease(entityId, out ShardEntityLease lease));
            Assert.True(lease.Epoch >= lastEpoch, "Authority epoch must be strictly non-decreasing.");
            lastEpoch = lease.Epoch;

            tick++;
            Assert.True(tick < 200_000u, "Ping-pong handoffs did not converge within tick budget.");
        }

        Assert.Equal(1000, completedCrossings);
        Assert.Equal(1, directory.EntityCount);
        Assert.True(
            shard1.TransfersAborted + shard2.TransfersAborted > 0,
            "10% S2S packet loss across 1,000 crossings should exercise abort/retry recovery paths.");
    }

    [Fact]
    public void Sharding_ExitTest2_ClientCrossing3Shards_ZeroDespawnRespawnFlicker()
    {
        var directory = new ShardDirectory();
        var shard1 = new ShardNode(new ShardBounds(new ShardId(1), 0f, 100f, -100f, 100f, 30f), directory, transferTimeoutTicks: 6);
        var shard2 = new ShardNode(new ShardBounds(new ShardId(2), 100f, 200f, -100f, 100f, 30f), directory, transferTimeoutTicks: 6);
        var shard3 = new ShardNode(new ShardBounds(new ShardId(3), 200f, 300f, -100f, 100f, 30f), directory, transferTimeoutTicks: 6);

        var s2sLossA = new NetConditionerOptions { PacketLoss = 0.05f, LatencyMs = 4f, Seed = 4242 };
        var s2sLossB = new NetConditionerOptions { PacketLoss = 0.05f, LatencyMs = 4f, Seed = 2424 };
        (InProcessNetTransport s12a, InProcessNetTransport s12b) = InProcessNetTransport.CreatePair(s2sLossA, s2sLossB);
        using var _12a = s12a;
        using var _12b = s12b;
        shard1.AddPeerLink(shard2.ShardId, s12a, new NetConnectionId(1));
        shard2.AddPeerLink(shard1.ShardId, s12b, new NetConnectionId(1));

        var s2sLossC = new NetConditionerOptions { PacketLoss = 0.05f, LatencyMs = 4f, Seed = 5353 };
        var s2sLossD = new NetConditionerOptions { PacketLoss = 0.05f, LatencyMs = 4f, Seed = 3535 };
        (InProcessNetTransport s23a, InProcessNetTransport s23b) = InProcessNetTransport.CreatePair(s2sLossC, s2sLossD);
        using var _23a = s23a;
        using var _23b = s23b;
        shard2.AddPeerLink(shard3.ShardId, s23a, new NetConnectionId(1));
        shard3.AddPeerLink(shard2.ShardId, s23b, new NetConnectionId(1));

        var gateway = new ShardGateway("gw-1", directory, frameCountBeforeCulling: 4);
        gateway.RegisterShard(shard1);
        gateway.RegisterShard(shard2);
        gateway.RegisterShard(shard3);

        var playerId = new NetEntityId(1, 1);
        var borderNpc1 = new NetEntityId(2, 1);
        var borderNpc2 = new NetEntityId(3, 1);
        shard1.SpawnAuthoritativeEntity(playerId, 10f, 0f, 0f);
        shard1.SpawnAuthoritativeEntity(borderNpc1, 98f, 0f, 0f);
        shard2.SpawnAuthoritativeEntity(borderNpc2, 198f, 0f, 0f);

        const ulong sessionToken = 0xCAFE_BABE_0001UL;
        Assert.True(gateway.ConnectClient(new NetConnectionId(10), sessionToken, playerId, viewRadius: 60f));

        var viewBuf = new ShardEntityState[64];
        var seenPlayerShards = new HashSet<ShardId>();
        var seenUniqueIds = new HashSet<NetEntityId>();

        // Track visibility state machine: 0=not-yet-seen, 1=visible, 2=exited-permanently (must NEVER return to 1).
        int npc1Phase = 0;
        int npc2Phase = 0;
        const double dt = 1.0 / 60.0;

        // Walk player smoothly from x = 10 to x = 280 across all 3 shards under 5% S2S packet loss.
        uint tick = 1;
        for (float x = 12f; x <= 280f; x += 4f)
        {
            gateway.RouteClientMoveInput(sessionToken, x, 0f, 0f, new NetTick(tick));
            for (int step = 0; step < 3; step++)
            {
                s12a.AdvanceConditioner(dt);
                s12b.AdvanceConditioner(dt);
                s23a.AdvanceConditioner(dt);
                s23b.AdvanceConditioner(dt);
                shard1.StepTick(new NetTick(tick));
                shard2.StepTick(new NetTick(tick));
                shard3.StepTick(new NetTick(tick));
                tick++;
            }

            int visibleCount = gateway.BuildMergedView(sessionToken, viewBuf);
            seenUniqueIds.Clear();
            bool playerPresent = false;
            bool npc1Present = false;
            bool npc2Present = false;

            for (int i = 0; i < visibleCount; i++)
            {
                Assert.True(seenUniqueIds.Add(viewBuf[i].NetId), $"Duplicate NetEntityId {viewBuf[i].NetId} in merged gateway view.");
                if (viewBuf[i].NetId == playerId)
                {
                    playerPresent = true;
                    seenPlayerShards.Add(viewBuf[i].AuthoritativeShard);
                }
                else if (viewBuf[i].NetId == borderNpc1)
                {
                    npc1Present = true;
                }
                else if (viewBuf[i].NetId == borderNpc2)
                {
                    npc2Present = true;
                }
            }

            Assert.True(playerPresent, $"Player entity flickered out of view at x={x}.");

            if (npc1Present)
            {
                Assert.NotEqual(2, npc1Phase); // Zero visible -> absent -> visible flicker!
                npc1Phase = 1;
            }
            else if (npc1Phase == 1)
            {
                npc1Phase = 2;
            }

            if (npc2Present)
            {
                Assert.NotEqual(2, npc2Phase); // Zero visible -> absent -> visible flicker!
                npc2Phase = 1;
            }
            else if (npc2Phase == 1)
            {
                npc2Phase = 2;
            }
        }

        Assert.Equal(3, seenPlayerShards.Count);
        Assert.True(npc1Phase >= 1, "borderNpc1 must have been continuously observed during crossing.");
        Assert.True(npc2Phase >= 1, "borderNpc2 must have been continuously observed during crossing.");
    }

    [Fact]
    public void Sharding_ExitTest3_GatewayCrash_CleanClientResumeOnBackupGateway()
    {
        var directory = new ShardDirectory();
        var shard1 = new ShardNode(new ShardBounds(new ShardId(1), 0f, 100f, -100f, 100f, 25f), directory);
        var shard2 = new ShardNode(new ShardBounds(new ShardId(2), 100f, 200f, -100f, 100f, 25f), directory);

        (InProcessNetTransport s12a, InProcessNetTransport s12b) = InProcessNetTransport.CreatePair();
        using var _12a = s12a;
        using var _12b = s12b;
        shard1.AddPeerLink(shard2.ShardId, s12a, new NetConnectionId(1));
        shard2.AddPeerLink(shard1.ShardId, s12b, new NetConnectionId(1));

        var primaryGw = new ShardGateway("gw-primary", directory);
        primaryGw.RegisterShard(shard1);
        primaryGw.RegisterShard(shard2);

        var backupGw = new ShardGateway("gw-backup", directory);
        backupGw.RegisterShard(shard1);
        backupGw.RegisterShard(shard2);

        var playerId = new NetEntityId(7, 1);
        shard1.SpawnAuthoritativeEntity(playerId, 90f, 0f, 0f);

        const ulong sessionToken = 0xDEAD_BEEF_4242UL;
        Assert.True(primaryGw.ConnectClient(new NetConnectionId(1), sessionToken, playerId, viewRadius: 50f));

        // Move player across border into Shard 2 via primary gateway.
        Assert.True(primaryGw.RouteClientMoveInput(sessionToken, 110f, 0f, 0f, new NetTick(1)));
        shard1.StepTick(new NetTick(1));
        shard2.StepTick(new NetTick(1));
        shard1.StepTick(new NetTick(2));
        shard2.StepTick(new NetTick(2));
        Assert.True(shard2.IsEffectiveAuthority(playerId));

        // Crash primary gateway!
        primaryGw.SimulateCrash();
        Assert.False(primaryGw.IsOnline);
        Assert.Equal(0, primaryGw.AttachedClientCount);
        Assert.False(primaryGw.RouteClientMoveInput(sessionToken, 115f, 0f, 0f, new NetTick(3)));

        // Client reconnects and resumes seamlessly on backup gateway via ShardDirectory + session token.
        Assert.True(backupGw.ResumeClient(new NetConnectionId(99), sessionToken, out ShardClientSession resumed));
        Assert.Equal(playerId, resumed.PlayerEntityId);
        Assert.Equal(shard2.ShardId, resumed.PrimaryShard);

        // Input routing and merged view work immediately on backup gateway.
        Assert.True(backupGw.RouteClientMoveInput(sessionToken, 125f, 0f, 0f, new NetTick(4)));
        var viewBuf = new ShardEntityState[16];
        int visible = backupGw.BuildMergedView(sessionToken, viewBuf);
        Assert.True(visible >= 1);
        Assert.Contains(viewBuf[..visible].ToArray(), s => s.NetId == playerId && System.MathF.Abs(s.X - 125f) < 0.01f);
    }

    [Fact]
    public void ReplicationManager_InterestPolicies_ScopeExitDestroy_AndOutOfRangeCleanup()
    {
        var registry = new NetComponentRegistry();
        registry.Register<NetTransform3D>(new NetTransform3DSerializer());

        using var serverWorld = new EntityWorld(maxEntities: 128);
        using var client1World = new EntityWorld(maxEntities: 128);
        using var client2World = new EntityWorld(maxEntities: 128);

        var grid = new SpatialInterestGrid(maxObjects: 64, cellSize: 32f);
        var filter = new SpatialInterestFilter(grid, maxConnections: 4, frameCountBeforeCulling: 4);
        var priority = new NetPriorityAccumulator(maxConnections: 4, maxTrackedPerConnection: 64);

        var serverMgr = new ReplicationManager(ReplicationRole.Server, registry, maxNetEntities: 64, maxLocalEntities: 128, maxConnections: 4)
        {
            InterestFilter = filter,
            PriorityAccumulator = priority,
        };
        var client1Mgr = new ReplicationManager(ReplicationRole.Client, registry, maxNetEntities: 64, maxLocalEntities: 128, maxConnections: 1);
        var client2Mgr = new ReplicationManager(ReplicationRole.Client, registry, maxNetEntities: 64, maxLocalEntities: 128, maxConnections: 1);

        (InProcessNetTransport serverTransport, InProcessNetTransport client1Transport) = InProcessNetTransport.CreatePair();
        using var _st = serverTransport;
        using var _c1t = client1Transport;
        using var client2Transport = serverTransport.AttachClient();

        serverMgr.ProcessTransportEvents(serverTransport, serverWorld);
        client1Mgr.ProcessTransportEvents(client1Transport, client1World);
        client2Mgr.ProcessTransportEvents(client2Transport, client2World);

        var conn1 = new NetConnectionId(1);
        var conn2 = new NetConnectionId(2);
        serverMgr.SetConnectionView(conn1, new NetConnectionView(conn1, 0f, 0f, viewRadius: 50f, teamMask: 0x1u));
        serverMgr.SetConnectionView(conn2, new NetConnectionView(conn2, 0f, 0f, viewRadius: 50f, teamMask: 0x2u));

        // 1) OwnerOnly entity owned by conn1, placed FAR outside spatial view radius (x=500) -> conn1 MUST see it, conn2 MUST NOT.
        Entity eOwner = serverWorld.Spawn();
        serverWorld.Table<NetTransform3D>().Set(eOwner.Id, new NetTransform3D(new Vector3(500f, 0f, 0f), Quaternion.Identity));
        NetEntityId ownerNetId = serverMgr.Replicate(eOwner.Id);
        serverMgr.SetReplicationPolicy(ownerNetId, NetInterestPolicy.OwnerOnly, owner: conn1);
        grid.UpdatePosition(ownerNetId.Index, 500f, 0f);

        // 2) TeamMask entity for team 0x1 at origin -> conn1 MUST see it, conn2 MUST NOT.
        Entity eTeam1 = serverWorld.Spawn();
        serverWorld.Table<NetTransform3D>().Set(eTeam1.Id, new NetTransform3D(new Vector3(5f, 0f, 0f), Quaternion.Identity));
        NetEntityId team1NetId = serverMgr.Replicate(eTeam1.Id);
        serverMgr.SetReplicationPolicy(team1NetId, NetInterestPolicy.TeamMask, teamMask: 0x1u);
        grid.UpdatePosition(team1NetId.Index, 5f, 0f);

        // 3) Spatial entity at x=10 -> both clients see it initially.
        Entity eSpatial = serverWorld.Spawn();
        serverWorld.Table<NetTransform3D>().Set(eSpatial.Id, new NetTransform3D(new Vector3(10f, 0f, 0f), Quaternion.Identity));
        NetEntityId spatialNetId = serverMgr.Replicate(eSpatial.Id);
        serverMgr.SetReplicationPolicy(spatialNetId, NetInterestPolicy.Spatial);
        grid.UpdatePosition(spatialNetId.Index, 10f, 0f);

        uint tick = 1;
        void StepAll(int count)
        {
            for (int i = 0; i < count; i++, tick++)
            {
                serverMgr.FlushTick(serverWorld, serverTransport, new NetTick(tick));
                client1Mgr.ProcessTransportEvents(client1Transport, client1World);
                client2Mgr.ProcessTransportEvents(client2Transport, client2World);
                client1Mgr.FlushTick(client1World, client1Transport, new NetTick(tick));
                client2Mgr.FlushTick(client2World, client2Transport, new NetTick(tick));
                serverMgr.ProcessTransportEvents(serverTransport, serverWorld);
            }
        }

        StepAll(3);

        // Verify OwnerOnly & TeamMask policies.
        Assert.True(client1Mgr.EntityMap.TryGetEntity(ownerNetId, out _), "Owner must see OwnerOnly entity even outside spatial radius.");
        Assert.False(client2Mgr.EntityMap.TryGetEntity(ownerNetId, out _), "Non-owner must NEVER see OwnerOnly entity.");
        Assert.True(client1Mgr.EntityMap.TryGetEntity(team1NetId, out _), "Matching team must see TeamMask entity.");
        Assert.False(client2Mgr.EntityMap.TryGetEntity(team1NetId, out _), "Non-matching team must NEVER see TeamMask entity.");
        Assert.True(client1Mgr.EntityMap.TryGetEntity(spatialNetId, out _));
        Assert.True(client2Mgr.EntityMap.TryGetEntity(spatialNetId, out _));

        // Move spatial entity out of range (x=200) -> stays visible for 4 hysteresis writes, then OpDestroy despawns it on both clients.
        serverWorld.Table<NetTransform3D>().Set(eSpatial.Id, new NetTransform3D(new Vector3(200f, 0f, 0f), Quaternion.Identity));
        grid.UpdatePosition(spatialNetId.Index, 200f, 0f);

        StepAll(4);
        Assert.True(client1Mgr.EntityMap.TryGetEntity(spatialNetId, out _), "Hysteresis should keep entity alive for 4 out-of-range writes.");

        StepAll(3);
        Assert.False(client1Mgr.EntityMap.TryGetEntity(spatialNetId, out _), "Scope-exit OpDestroy should despawn entity after hysteresis expires.");
        Assert.False(client2Mgr.EntityMap.TryGetEntity(spatialNetId, out _));

        // Move spatial entity back into range (x=10) -> must cleanly re-create on client despite earlier scope-exit OpDestroy!
        serverWorld.Table<NetTransform3D>().Set(eSpatial.Id, new NetTransform3D(new Vector3(10f, 0f, 0f), Quaternion.Identity));
        grid.UpdatePosition(spatialNetId.Index, 10f, 0f);
        StepAll(3);
        Assert.True(client1Mgr.EntityMap.TryGetEntity(spatialNetId, out _), "Entity re-entering scope must re-create cleanly on client.");

        // Out-of-range destroy cleanup: move client1's view far away so eTeam1 is out of spatial range, then StopReplicating all 3 entities.
        serverMgr.SetConnectionView(conn1, new NetConnectionView(conn1, -500f, 0f, viewRadius: 50f, teamMask: 0x1u));
        serverMgr.StopReplicating(eOwner.Id);
        serverMgr.StopReplicating(eTeam1.Id);
        serverMgr.StopReplicating(eSpatial.Id);

        StepAll(4);

        // Every net slot must be released cleanly with zero leaks and removed from SpatialInterestGrid.
        Assert.Equal(0, serverMgr.ReplicatedEntityCount);
        Assert.False(grid.TryGetPosition(ownerNetId.Index, out _, out _));
        Assert.False(grid.TryGetPosition(team1NetId.Index, out _, out _));
        Assert.False(grid.TryGetPosition(spatialNetId.Index, out _, out _));
        Assert.False(client1Mgr.EntityMap.TryGetEntity(ownerNetId, out _));
        Assert.False(client1Mgr.EntityMap.TryGetEntity(team1NetId, out _));
        Assert.False(client1Mgr.EntityMap.TryGetEntity(spatialNetId, out _));
    }
}
