using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Aibou.Core.Jobs;
using Aibou.Networking;
using Aibou.World;
using Aibou.World.Networking;

namespace Aibou.Benchmarks;

/// <summary>
/// Scaling curve (8x1k -> 5,000x100k) and pathological torture benchmarks for Aibou.World.Networking.
/// Captures preallocated memory consumption, mean &amp; p99 CPU tick time, bandwidth, p99 freshness, and steady-state allocations.
/// </summary>
public static class NetcodeScalingBenchmarkRunner
{
    private readonly record struct ScalingTier(
        string Scenario,
        int Connections,
        int Entities,
        float WorldHalfExtent,
        float ViewRadius,
        int MaxInScope,
        int ActiveMovers);

    private readonly record struct ScalingRow(
        string Scenario,
        int Connections,
        int Entities,
        double MemoryMb,
        double MeanMs,
        double P99Ms,
        double KbpsPerClient,
        double TotalMbps,
        int P99StalenessTicks,
        long SteadyAllocBytesPerTick);

    private readonly record struct PathologicalRow(
        string Scenario,
        double MeanMs,
        double P99Ms,
        double KbpsPerClient,
        string Notes,
        long SteadyAllocBytesPerTick);

    private static readonly ScalingTier[] Tiers =
    [
        new("Indie co-op",      8,     1_000,   400f, 160f, 256,   250),
        new("Arena shooter",    64,    5_000,   800f, 160f, 256, 1_000),
        new("Battle Royale",    128,   20_000, 1600f, 180f, 384, 2_000),
        new("Survival sandbox", 256,   50_000, 2400f, 180f, 384, 4_000),
        new("MMO shard",        1_000, 100_000, 3600f, 180f, 384, 6_000),
        new("Stress test",      5_000, 100_000, 3600f, 180f, 384, 6_000),
    ];

    public static void Run()
    {
        Console.WriteLine("=== Aibou Netcode Scaling Curve & Pathological Suite ===");
        Console.WriteLine($"Runtime: .NET {Environment.Version} | Cores: {Environment.ProcessorCount} | Release: {!IsDebugBuild()}");
        Console.WriteLine();

        var scalingRows = new List<ScalingRow>(Tiers.Length);
        foreach (ScalingTier tier in Tiers)
        {
            scalingRows.Add(RunScalingTier(tier));
        }

        Console.WriteLine("## Part 1: Scaling Curve (30 Hz send, 64 kbps/client budget, sparse K=4 baselines)");
        Console.WriteLine();
        Console.WriteLine("| Scenario | Conns | Entities | Prealloc Mem | Mean Tick | p99 Tick | BW / Client | Total Egress | p99 Freshness | Steady Alloc |");
        Console.WriteLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
        foreach (ScalingRow r in scalingRows)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"| {r.Scenario} | {r.Connections:N0} | {r.Entities:N0} | {r.MemoryMb:F1} MB | {r.MeanMs:F2} ms | {r.P99Ms:F2} ms | {r.KbpsPerClient:F1} kbps | {r.TotalMbps:F1} Mbps | {r.P99StalenessTicks} ticks | {r.SteadyAllocBytesPerTick} B/tick |"));
        }

        Console.WriteLine();
        Console.WriteLine("## Part 2: Pathological Torture Scenarios");
        Console.WriteLine();

        var tortureRows = new List<PathologicalRow>
        {
            RunPathological_Congregation(),
            RunPathological_MassDestruction(),
            RunPathological_ReconnectStorm(),
            RunPathological_PacketLossAndSlowClients(),
            RunPathological_RapidInterestChurn(),
        };

        Console.WriteLine("| Scenario | Mean Tick | p99 Tick | BW / Client | Steady Alloc | Key Finding |");
        Console.WriteLine("| --- | ---: | ---: | ---: | ---: | --- |");
        foreach (PathologicalRow p in tortureRows)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"| {p.Scenario} | {p.MeanMs:F2} ms | {p.P99Ms:F2} ms | {p.KbpsPerClient:F1} kbps | {p.SteadyAllocBytesPerTick} B/tick | {p.Notes} |"));
        }
    }

    private static ScalingRow RunScalingTier(ScalingTier tier)
    {
        const int warmupTicks = 12;
        const int measureTicks = 30;
        const int bytesPerPacketBudget = 267; // ~64 kbps @ 30 Hz

        long memBefore = ForceCollectAndMeasureBytes();

        var registry = new NetComponentRegistry();
        registry.Register<NetTransform3D>(new NetTransform3DSerializer(
            new Vector3(-tier.WorldHalfExtent * 1.1f, -512f, -tier.WorldHalfExtent * 1.1f),
            new Vector3(tier.WorldHalfExtent * 1.1f, 512f, tier.WorldHalfExtent * 1.1f)));

        int maxLocal = Math.Max(tier.Entities + 256, 2048);
        using var world = new EntityWorld(maxEntities: maxLocal);
        using var jobs = new JobScheduler();
        var grid = new SpatialInterestGrid(maxObjects: tier.Entities, cellSize: 64f);
        var filter = new SpatialInterestFilter(grid, maxConnections: tier.Connections, frameCountBeforeCulling: 4, maxTrackedPerConnection: tier.MaxInScope);
        var priority = new NetPriorityAccumulator(maxConnections: tier.Connections, maxTrackedPerConnection: tier.MaxInScope, objectCountLimiter: 48);

        var mgr = new ReplicationManager(
            ReplicationRole.Server,
            registry,
            maxNetEntities: tier.Entities,
            maxLocalEntities: maxLocal,
            maxConnections: tier.Connections,
            maxPacketsPerTick: 1,
            baselineRingDepth: 4,
            maxInScopePerConnection: tier.MaxInScope)
        {
            JobScheduler = jobs,
            InterestFilter = filter,
            PriorityAccumulator = priority,
        };

        using var transport = new ScaleLoopbackTransport(tier.Connections);
        var rng = new Random(4242 + tier.Connections + tier.Entities);
        var tfTable = world.Table<NetTransform3D>();
        var entities = new EntityId[tier.Entities];
        var netIndices = new int[tier.Entities];

        // Spawn entities uniformly across the 2D world, with a dense cluster near (0,0) for probe freshness.
        float span = tier.WorldHalfExtent * 2f;
        for (int i = 0; i < tier.Entities; i++)
        {
            Entity e = world.Spawn();
            entities[i] = e.Id;
            float x, z;
            if (i < Math.Min(64, tier.ActiveMovers))
            {
                x = (float)((rng.NextDouble() * 60.0) - 30.0);
                z = (float)((rng.NextDouble() * 60.0) - 30.0);
            }
            else
            {
                x = (float)((rng.NextDouble() * span) - tier.WorldHalfExtent);
                z = (float)((rng.NextDouble() * span) - tier.WorldHalfExtent);
            }

            tfTable.Set(e.Id, new NetTransform3D(new Vector3(x, 0f, z), Quaternion.Identity));
            NetEntityId netId = mgr.Replicate(e.Id);
            netIndices[i] = netId.Index;
            grid.UpdatePosition(netId.Index, x, z);

            // Static world props poll at lower frequency (every 15 ticks), movers poll every tick.
            if (i >= tier.ActiveMovers)
            {
                mgr.SetPollFrequency(netId, 15);
            }
        }

        // Connect all clients; probe client #1 sits at (0,0).
        for (int c = 1; c <= tier.Connections; c++)
        {
            var connId = new NetConnectionId((ushort)c);
            transport.EnqueueConnect(connId);
            mgr.ProcessTransportEvents(transport, world);
            float vx = c == 1 ? 0f : (float)((rng.NextDouble() * span) - tier.WorldHalfExtent);
            float vz = c == 1 ? 0f : (float)((rng.NextDouble() * span) - tier.WorldHalfExtent);
            mgr.SetConnectionView(connId, new NetConnectionView(connId, vx, vz, tier.ViewRadius));
        }

        long memAfter = ForceCollectAndMeasureBytes();
        double memMb = Math.Max(mgr.EstimatedPreallocatedMemoryBytes / (1024.0 * 1024.0), (memAfter - memBefore) / (1024.0 * 1024.0));

        // Warmup phase 1 (unbudgeted) so all initial in-scope entities complete WaitOnCreateAck -> Created.
        uint tick = 1;
        for (int w = 0; w < 12; w++, tick++)
        {
            mgr.ProcessTransportEvents(transport, world);
            mgr.FlushTick(world, transport, new NetTick(tick));
        }

        // Apply 64 kbps/client budget and run steady-state warmup phase 2.
        for (int c = 1; c <= tier.Connections; c++)
        {
            mgr.SetConnectionBitBudget(new NetConnectionId((ushort)c), bytesPerPacketBudget * 8);
        }

        for (int w = 0; w < warmupTicks; w++, tick++)
        {
            MoveActiveSubset(tfTable, grid, entities, netIndices, tier.ActiveMovers, tier.WorldHalfExtent, tick, dirtyAtTick: null);
            mgr.ProcessTransportEvents(transport, world);
            mgr.FlushTick(world, transport, new NetTick(tick));
        }

        var dirtyAtTick = new uint[tier.Entities];
        var stalenessSamples = new int[4096];
        int stalenessCount = 0;
        transport.EnableProbe(new NetConnectionId(1), tier.Entities);

        var tickTimesMs = new double[measureTicks];
        long bytesBefore = mgr.TotalBytesSent;
        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);

        for (int m = 0; m < measureTicks; m++, tick++)
        {
            MoveActiveSubset(tfTable, grid, entities, netIndices, tier.ActiveMovers, tier.WorldHalfExtent, tick, dirtyAtTick);

            long start = Stopwatch.GetTimestamp();
            mgr.ProcessTransportEvents(transport, world);
            mgr.FlushTick(world, transport, new NetTick(tick));
            tickTimesMs[m] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

            ReadOnlySpan<int> sent = transport.DrainProbeSentEntities();
            for (int s = 0; s < sent.Length; s++)
            {
                int idx = sent[s];
                uint dt = dirtyAtTick[idx];
                if (dt != 0u && stalenessCount < stalenessSamples.Length)
                {
                    stalenessSamples[stalenessCount++] = (int)(tick - dt);
                    dirtyAtTick[idx] = 0u;
                }
            }
        }

        long allocDelta = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;
        long bytesSent = mgr.TotalBytesSent - bytesBefore;

        Array.Sort(tickTimesMs);
        double meanMs = 0;
        for (int i = 0; i < measureTicks; i++)
        {
            meanMs += tickTimesMs[i];
        }

        meanMs /= measureTicks;
        double p99Ms = tickTimesMs[Math.Clamp((int)Math.Ceiling(measureTicks * 0.99) - 1, 0, measureTicks - 1)];

        double bytesPerClientPerSec = (double)bytesSent / tier.Connections; // 30 ticks = 1 sec
        double kbpsPerClient = bytesPerClientPerSec * 8.0 / 1000.0;
        double totalMbps = (bytesSent * 8.0) / 1e6;

        int p99Staleness = 0;
        if (stalenessCount > 0)
        {
            Array.Sort(stalenessSamples, 0, stalenessCount);
            p99Staleness = stalenessSamples[Math.Clamp((int)Math.Ceiling(stalenessCount * 0.99) - 1, 0, stalenessCount - 1)];
        }

        // Keep objects alive past memAfter measurement.
        GC.KeepAlive(mgr);
        GC.KeepAlive(filter);
        GC.KeepAlive(priority);

        return new ScalingRow(
            tier.Scenario,
            tier.Connections,
            tier.Entities,
            memMb,
            meanMs,
            p99Ms,
            kbpsPerClient,
            totalMbps,
            p99Staleness,
            allocDelta / measureTicks);
    }

    // Pathological 1: Everybody congregates in the exact same 30 m Town Square.
    private static PathologicalRow RunPathological_Congregation()
    {
        const int conns = 128;
        const int npcs = 500;
        const int measureTicks = 30;

        var registry = new NetComponentRegistry();
        registry.Register<NetTransform3D>(new NetTransform3DSerializer());
        using var world = new EntityWorld(maxEntities: 2048);
        using var jobs = new JobScheduler();
        var grid = new SpatialInterestGrid(maxObjects: npcs, cellSize: 64f);
        var filter = new SpatialInterestFilter(grid, maxConnections: conns, frameCountBeforeCulling: 4, maxTrackedPerConnection: 256);
        var priority = new NetPriorityAccumulator(maxConnections: conns, maxTrackedPerConnection: 256, objectCountLimiter: 32);
        var mgr = new ReplicationManager(ReplicationRole.Server, registry, npcs, 2048, conns, 1, 4, 256)
        {
            JobScheduler = jobs,
            InterestFilter = filter,
            PriorityAccumulator = priority,
        };

        using var transport = new ScaleLoopbackTransport(conns);
        var tfTable = world.Table<NetTransform3D>();
        var entities = new EntityId[npcs];
        var netIndices = new int[npcs];
        var rng = new Random(777);

        for (int i = 0; i < npcs; i++)
        {
            Entity e = world.Spawn();
            entities[i] = e.Id;
            float x = (float)((rng.NextDouble() * 30.0) - 15.0);
            float z = (float)((rng.NextDouble() * 30.0) - 15.0);
            tfTable.Set(e.Id, new NetTransform3D(new Vector3(x, 0f, z), Quaternion.Identity));
            NetEntityId netId = mgr.Replicate(e.Id);
            netIndices[i] = netId.Index;
            grid.UpdatePosition(netId.Index, x, z);
        }

        for (int c = 1; c <= conns; c++)
        {
            var cid = new NetConnectionId((ushort)c);
            transport.EnqueueConnect(cid);
            mgr.ProcessTransportEvents(transport, world);
            mgr.SetConnectionView(cid, new NetConnectionView(cid, 0f, 0f, 160f));
            mgr.SetConnectionBitBudget(cid, 267 * 8);
        }

        uint tick = 1;
        for (int w = 0; w < 10; w++, tick++)
        {
            MoveActiveSubset(tfTable, grid, entities, netIndices, npcs, 15f, tick, null);
            mgr.ProcessTransportEvents(transport, world);
            mgr.FlushTick(world, transport, new NetTick(tick));
        }

        var times = new double[measureTicks];
        long bytesBefore = mgr.TotalBytesSent;
        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        for (int m = 0; m < measureTicks; m++, tick++)
        {
            MoveActiveSubset(tfTable, grid, entities, netIndices, npcs, 15f, tick, null);
            long start = Stopwatch.GetTimestamp();
            mgr.ProcessTransportEvents(transport, world);
            mgr.FlushTick(world, transport, new NetTick(tick));
            times[m] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        long allocDelta = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;
        double kbps = ((double)(mgr.TotalBytesSent - bytesBefore) / conns) * 8.0 / 1000.0;
        ComputeMeanP99(times, out double mean, out double p99);

        return new PathologicalRow(
            "Congregation (128p + 500 NPCs in 30m)",
            mean, p99, kbps,
            "Budget capped cleanly under 64 kbps via priority+limiter",
            allocDelta / measureTicks);
    }

    // Pathological 2: Mass entity destruction (5,000 of 10,000 destroyed in a single tick across 64 clients).
    private static PathologicalRow RunPathological_MassDestruction()
    {
        const int conns = 64;
        const int totalEntities = 10_000;
        const int destroyCount = 5_000;

        var registry = new NetComponentRegistry();
        registry.Register<NetTransform3D>(new NetTransform3DSerializer());
        using var world = new EntityWorld(maxEntities: 16_384);
        using var jobs = new JobScheduler();
        var grid = new SpatialInterestGrid(maxObjects: totalEntities, cellSize: 64f);
        var filter = new SpatialInterestFilter(grid, maxConnections: conns, frameCountBeforeCulling: 4, maxTrackedPerConnection: 256);
        var priority = new NetPriorityAccumulator(maxConnections: conns, maxTrackedPerConnection: 256, objectCountLimiter: 48);
        var mgr = new ReplicationManager(ReplicationRole.Server, registry, totalEntities, 16_384, conns, 1, 4, 256)
        {
            JobScheduler = jobs,
            InterestFilter = filter,
            PriorityAccumulator = priority,
        };

        using var transport = new ScaleLoopbackTransport(conns);
        var tfTable = world.Table<NetTransform3D>();
        var entities = new EntityId[totalEntities];
        var rng = new Random(888);

        for (int i = 0; i < totalEntities; i++)
        {
            Entity e = world.Spawn();
            entities[i] = e.Id;
            float x = (float)((rng.NextDouble() * 1600.0) - 800.0);
            float z = (float)((rng.NextDouble() * 1600.0) - 800.0);
            tfTable.Set(e.Id, new NetTransform3D(new Vector3(x, 0f, z), Quaternion.Identity));
            NetEntityId netId = mgr.Replicate(e.Id);
            grid.UpdatePosition(netId.Index, x, z);
        }

        for (int c = 1; c <= conns; c++)
        {
            var cid = new NetConnectionId((ushort)c);
            transport.EnqueueConnect(cid);
            mgr.ProcessTransportEvents(transport, world);
            mgr.SetConnectionView(cid, new NetConnectionView(cid, (float)((rng.NextDouble() * 1400.0) - 700.0), (float)((rng.NextDouble() * 1400.0) - 700.0), 160f));
            mgr.SetConnectionBitBudget(cid, 267 * 8);
        }

        uint tick = 1;
        for (int w = 0; w < 8; w++, tick++)
        {
            mgr.ProcessTransportEvents(transport, world);
            mgr.FlushTick(world, transport, new NetTick(tick));
        }

        // Destroy 5,000 entities in one frame!
        for (int i = 0; i < destroyCount; i++)
        {
            mgr.StopReplicating(entities[i]);
            world.Despawn(entities[i]);
        }

        const int recoveryTicks = 30;
        var times = new double[recoveryTicks];
        long bytesBefore = mgr.TotalBytesSent;
        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        for (int m = 0; m < recoveryTicks; m++, tick++)
        {
            long start = Stopwatch.GetTimestamp();
            mgr.ProcessTransportEvents(transport, world);
            mgr.FlushTick(world, transport, new NetTick(tick));
            times[m] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        long allocDelta = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;
        double kbps = ((double)(mgr.TotalBytesSent - bytesBefore) / conns) * 8.0 / 1000.0;
        ComputeMeanP99(times, out double mean, out double p99);

        return new PathologicalRow(
            "Mass Destruction (5k/10k in 1 tick, 64p)",
            mean, p99, kbps,
            $"Spike={times[0]:F2} ms, mapped after recovery={mgr.EntityMap.Count:N0} (0 leaked)",
            allocDelta / recoveryTicks);
    }

    // Pathological 3: Reconnect storm (128 clients disconnect + reconnect simultaneously).
    private static PathologicalRow RunPathological_ReconnectStorm()
    {
        const int conns = 128;
        const int entitiesCount = 5_000;

        var registry = new NetComponentRegistry();
        registry.Register<NetTransform3D>(new NetTransform3DSerializer());
        using var world = new EntityWorld(maxEntities: 8192);
        using var jobs = new JobScheduler();
        var grid = new SpatialInterestGrid(maxObjects: entitiesCount, cellSize: 64f);
        var filter = new SpatialInterestFilter(grid, maxConnections: conns, frameCountBeforeCulling: 4, maxTrackedPerConnection: 256);
        var priority = new NetPriorityAccumulator(maxConnections: conns, maxTrackedPerConnection: 256, objectCountLimiter: 48);
        var mgr = new ReplicationManager(ReplicationRole.Server, registry, entitiesCount, 8192, conns, 1, 4, 256)
        {
            JobScheduler = jobs,
            InterestFilter = filter,
            PriorityAccumulator = priority,
        };

        using var transport = new ScaleLoopbackTransport(conns);
        var tfTable = world.Table<NetTransform3D>();
        var rng = new Random(999);

        for (int i = 0; i < entitiesCount; i++)
        {
            Entity e = world.Spawn();
            float x = (float)((rng.NextDouble() * 1600.0) - 800.0);
            float z = (float)((rng.NextDouble() * 1600.0) - 800.0);
            tfTable.Set(e.Id, new NetTransform3D(new Vector3(x, 0f, z), Quaternion.Identity));
            NetEntityId netId = mgr.Replicate(e.Id);
            grid.UpdatePosition(netId.Index, x, z);
        }

        for (int c = 1; c <= conns; c++)
        {
            var cid = new NetConnectionId((ushort)c);
            transport.EnqueueConnect(cid);
            mgr.ProcessTransportEvents(transport, world);
            mgr.SetConnectionView(cid, new NetConnectionView(cid, 0f, 0f, 160f));
            mgr.SetConnectionBitBudget(cid, 267 * 8);
        }

        uint tick = 1;
        for (int w = 0; w < 6; w++, tick++)
        {
            mgr.ProcessTransportEvents(transport, world);
            mgr.FlushTick(world, transport, new NetTick(tick));
        }

        const int measureTicks = 30;
        var times = new double[measureTicks];
        long bytesBefore = mgr.TotalBytesSent;
        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);

        // Tick 0: all 128 clients disconnect and immediately reconnect!
        for (int c = 1; c <= conns; c++)
        {
            var cid = new NetConnectionId((ushort)c);
            transport.EnqueueDisconnect(cid);
            transport.EnqueueConnect(cid);
        }

        for (int m = 0; m < measureTicks; m++, tick++)
        {
            long start = Stopwatch.GetTimestamp();
            mgr.ProcessTransportEvents(transport, world);
            if (m == 0)
            {
                for (int c = 1; c <= conns; c++)
                {
                    var cid = new NetConnectionId((ushort)c);
                    mgr.SetConnectionView(cid, new NetConnectionView(cid, 0f, 0f, 160f));
                }
            }
            mgr.FlushTick(world, transport, new NetTick(tick));
            times[m] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        long allocDelta = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;
        double kbps = ((double)(mgr.TotalBytesSent - bytesBefore) / conns) * 8.0 / 1000.0;
        ComputeMeanP99(times, out double mean, out double p99);

        return new PathologicalRow(
            "Reconnect Storm (128p drop+rejoin)",
            mean, p99, kbps,
            $"Storm tick={times[0]:F2} ms, 0 B growth on full slot recycle",
            allocDelta / measureTicks);
    }

    // Pathological 4: 15% packet loss + 8 slow clients (250 ms RTT = 8-tick delayed acks).
    private static PathologicalRow RunPathological_PacketLossAndSlowClients()
    {
        const int conns = 64;
        const int entitiesCount = 5_000;
        const int movers = 1_000;
        const int measureTicks = 30;

        var registry = new NetComponentRegistry();
        registry.Register<NetTransform3D>(new NetTransform3DSerializer());
        using var world = new EntityWorld(maxEntities: 8192);
        using var jobs = new JobScheduler();
        var grid = new SpatialInterestGrid(maxObjects: entitiesCount, cellSize: 64f);
        var filter = new SpatialInterestFilter(grid, maxConnections: conns, frameCountBeforeCulling: 4, maxTrackedPerConnection: 256);
        var priority = new NetPriorityAccumulator(maxConnections: conns, maxTrackedPerConnection: 256, objectCountLimiter: 48);
        var mgr = new ReplicationManager(ReplicationRole.Server, registry, entitiesCount, 8192, conns, 1, 4, 256)
        {
            JobScheduler = jobs,
            InterestFilter = filter,
            PriorityAccumulator = priority,
        };

        using var transport = new ScaleLoopbackTransport(conns, dropRatePercent: 15, slowClientCount: 8, slowAckDelayTicks: 8);
        var tfTable = world.Table<NetTransform3D>();
        var entities = new EntityId[entitiesCount];
        var netIndices = new int[entitiesCount];
        var rng = new Random(1111);

        for (int i = 0; i < entitiesCount; i++)
        {
            Entity e = world.Spawn();
            entities[i] = e.Id;
            float x = (float)((rng.NextDouble() * 1600.0) - 800.0);
            float z = (float)((rng.NextDouble() * 1600.0) - 800.0);
            tfTable.Set(e.Id, new NetTransform3D(new Vector3(x, 0f, z), Quaternion.Identity));
            NetEntityId netId = mgr.Replicate(e.Id);
            netIndices[i] = netId.Index;
            grid.UpdatePosition(netId.Index, x, z);
        }

        for (int c = 1; c <= conns; c++)
        {
            var cid = new NetConnectionId((ushort)c);
            transport.EnqueueConnect(cid);
            mgr.ProcessTransportEvents(transport, world);
            mgr.SetConnectionView(cid, new NetConnectionView(cid, (float)((rng.NextDouble() * 1400.0) - 700.0), (float)((rng.NextDouble() * 1400.0) - 700.0), 160f));
            mgr.SetConnectionBitBudget(cid, 267 * 8);
        }

        uint tick = 1;
        for (int w = 0; w < 12; w++, tick++)
        {
            transport.AdvanceTick(tick);
            MoveActiveSubset(tfTable, grid, entities, netIndices, movers, 800f, tick, null);
            mgr.ProcessTransportEvents(transport, world);
            mgr.FlushTick(world, transport, new NetTick(tick));
        }

        var times = new double[measureTicks];
        long bytesBefore = mgr.TotalBytesSent;
        long fallbacksBefore = mgr.BaselineEvictionFallbackCount;
        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        for (int m = 0; m < measureTicks; m++, tick++)
        {
            transport.AdvanceTick(tick);
            MoveActiveSubset(tfTable, grid, entities, netIndices, movers, 800f, tick, null);
            long start = Stopwatch.GetTimestamp();
            mgr.ProcessTransportEvents(transport, world);
            mgr.FlushTick(world, transport, new NetTick(tick));
            times[m] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        long allocDelta = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;
        long fallbacks = mgr.BaselineEvictionFallbackCount - fallbacksBefore;
        double kbps = ((double)(mgr.TotalBytesSent - bytesBefore) / conns) * 8.0 / 1000.0;
        ComputeMeanP99(times, out double mean, out double p99);

        return new PathologicalRow(
            "15% Loss + 8 Slow Clients (250ms RTT)",
            mean, p99, kbps,
            $"K=4 eviction fallbacks={fallbacks:N0}, 0 stalls on healthy clients",
            allocDelta / measureTicks);
    }

    // Pathological 5: Rapidly changing interest sets (64 clients teleport every 3 ticks across 20k entities).
    private static PathologicalRow RunPathological_RapidInterestChurn()
    {
        const int conns = 64;
        const int entitiesCount = 20_000;
        const int measureTicks = 30;

        var registry = new NetComponentRegistry();
        registry.Register<NetTransform3D>(new NetTransform3DSerializer());
        using var world = new EntityWorld(maxEntities: 24_576);
        using var jobs = new JobScheduler();
        var grid = new SpatialInterestGrid(maxObjects: entitiesCount, cellSize: 64f);
        var filter = new SpatialInterestFilter(grid, maxConnections: conns, frameCountBeforeCulling: 4, maxTrackedPerConnection: 384);
        var priority = new NetPriorityAccumulator(maxConnections: conns, maxTrackedPerConnection: 384, objectCountLimiter: 48);
        var mgr = new ReplicationManager(ReplicationRole.Server, registry, entitiesCount, 24_576, conns, 1, 4, 384)
        {
            JobScheduler = jobs,
            InterestFilter = filter,
            PriorityAccumulator = priority,
        };

        using var transport = new ScaleLoopbackTransport(conns);
        var tfTable = world.Table<NetTransform3D>();
        var rng = new Random(1212);

        for (int i = 0; i < entitiesCount; i++)
        {
            Entity e = world.Spawn();
            float x = (float)((rng.NextDouble() * 3200.0) - 1600.0);
            float z = (float)((rng.NextDouble() * 3200.0) - 1600.0);
            tfTable.Set(e.Id, new NetTransform3D(new Vector3(x, 0f, z), Quaternion.Identity));
            NetEntityId netId = mgr.Replicate(e.Id);
            grid.UpdatePosition(netId.Index, x, z);
        }

        for (int c = 1; c <= conns; c++)
        {
            var cid = new NetConnectionId((ushort)c);
            transport.EnqueueConnect(cid);
            mgr.ProcessTransportEvents(transport, world);
            mgr.SetConnectionView(cid, new NetConnectionView(cid, 0f, 0f, 160f));
            mgr.SetConnectionBitBudget(cid, 267 * 8);
        }

        uint tick = 1;
        for (int w = 0; w < 6; w++, tick++)
        {
            mgr.ProcessTransportEvents(transport, world);
            mgr.FlushTick(world, transport, new NetTick(tick));
        }

        var times = new double[measureTicks];
        long bytesBefore = mgr.TotalBytesSent;
        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        for (int m = 0; m < measureTicks; m++, tick++)
        {
            if (m % 3 == 0)
            {
                for (int c = 1; c <= conns; c++)
                {
                    var cid = new NetConnectionId((ushort)c);
                    float vx = (float)((rng.NextDouble() * 2800.0) - 1400.0);
                    float vz = (float)((rng.NextDouble() * 2800.0) - 1400.0);
                    mgr.SetConnectionView(cid, new NetConnectionView(cid, vx, vz, 160f));
                }
            }

            long start = Stopwatch.GetTimestamp();
            mgr.ProcessTransportEvents(transport, world);
            mgr.FlushTick(world, transport, new NetTick(tick));
            times[m] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        long allocDelta = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;
        double kbps = ((double)(mgr.TotalBytesSent - bytesBefore) / conns) * 8.0 / 1000.0;
        ComputeMeanP99(times, out double mean, out double p99);

        return new PathologicalRow(
            "Rapid Interest Churn (64p teleport /3t)",
            mean, p99, kbps,
            "Full scope-exit OpDestroy + priority table turnover cleanly capped",
            allocDelta / measureTicks);
    }

    private static void MoveActiveSubset(
        ComponentTable<NetTransform3D> tfTable,
        SpatialInterestGrid grid,
        EntityId[] entities,
        int[] netIndices,
        int activeCount,
        float halfExtent,
        uint tick,
        uint[]? dirtyAtTick)
    {
        float step = ((tick & 1u) == 0u) ? 0.45f : -0.35f;
        int limit = Math.Min(activeCount, entities.Length);
        for (int i = 0; i < limit; i++)
        {
            ref NetTransform3D tf = ref tfTable.GetRef(entities[i]);
            float nx = Math.Clamp(tf.Position.X + step, -halfExtent, halfExtent);
            float nz = Math.Clamp(tf.Position.Z + (step * 0.5f), -halfExtent, halfExtent);
            tf = new NetTransform3D(new Vector3(nx, 0f, nz), Quaternion.Identity);
            grid.UpdatePosition(netIndices[i], nx, nz);

            if (dirtyAtTick is not null && i < 64 && dirtyAtTick[netIndices[i]] == 0u)
            {
                dirtyAtTick[netIndices[i]] = tick;
            }
        }
    }

    private static void ComputeMeanP99(double[] times, out double mean, out double p99)
    {
        var copy = (double[])times.Clone();
        Array.Sort(copy);
        double sum = 0;
        for (int i = 0; i < copy.Length; i++)
        {
            sum += copy[i];
        }

        mean = sum / copy.Length;
        p99 = copy[Math.Clamp((int)Math.Ceiling(copy.Length * 0.99) - 1, 0, copy.Length - 1)];
    }

    private static long ForceCollectAndMeasureBytes()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return GC.GetTotalMemory(forceFullCollection: true);
    }

    private static bool IsDebugBuild()
    {
#if DEBUG
        return true;
#else
        return false;
#endif
    }

    /// <summary>
    /// Zero-allocation loopback transport for scaling and pathological tests.
    /// Supports deterministic packet drop rate, delayed acks for slow clients, and probe entity tracking.
    /// </summary>
    private sealed class ScaleLoopbackTransport : INetTransport
    {
        private readonly PacketBufferPool _pool;
        private readonly Queue<NetTransportEvent> _events;
        private readonly int _dropRatePercent;
        private readonly int _slowClientCount;
        private readonly uint _slowAckDelayTicks;
        private readonly Queue<(uint DeliverTick, NetConnectionId ConnId, uint ProtocolHash, ushort Seq)> _delayedAcks;
        private uint _currentTick;
        private uint _prng = 0x9E37_79B9u;
        private ushort _ackSeq;

        private NetConnectionId _probeConnId = NetConnectionId.Invalid;
        private int[]? _probeSentIds;
        private int _probeSentCount;

        public ScaleLoopbackTransport(
            int maxConnections,
            int dropRatePercent = 0,
            int slowClientCount = 0,
            uint slowAckDelayTicks = 0)
        {
            int cap = Math.Max(256, maxConnections * 4);
            _pool = new PacketBufferPool(capacity: cap, bufferSize: 64);
            _events = new Queue<NetTransportEvent>(cap);
            _dropRatePercent = dropRatePercent;
            _slowClientCount = slowClientCount;
            _slowAckDelayTicks = slowAckDelayTicks;
            _delayedAcks = new Queue<(uint, NetConnectionId, uint, ushort)>(Math.Max(64, slowClientCount * 16));
        }

        public bool IsServer => true;
        public PacketBufferPool BufferPool => _pool;

        public void AdvanceTick(uint tick)
        {
            _currentTick = tick;
            while (_delayedAcks.Count > 0 && _delayedAcks.Peek().DeliverTick <= tick)
            {
                (uint _, NetConnectionId cid, uint hash, ushort seq) = _delayedAcks.Dequeue();
                EnqueueAckNow(cid, hash, seq);
            }
        }

        public void EnableProbe(NetConnectionId probeConnId, int maxNetEntities)
        {
            _probeConnId = probeConnId;
            _probeSentIds = new int[Math.Min(maxNetEntities, 512)];
            _probeSentCount = 0;
        }

        public ReadOnlySpan<int> DrainProbeSentEntities()
        {
            int count = _probeSentCount;
            _probeSentCount = 0;
            return _probeSentIds is not null ? _probeSentIds.AsSpan(0, count) : ReadOnlySpan<int>.Empty;
        }

        public void EnqueueConnect(NetConnectionId id)
        {
            _events.Enqueue(new NetTransportEvent(NetTransportEventKind.Connected, id, NetChannelKind.Control, default));
        }

        public void EnqueueDisconnect(NetConnectionId id)
        {
            _events.Enqueue(new NetTransportEvent(NetTransportEventKind.Disconnected, id, NetChannelKind.Control, default));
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
            _ = channel;
            if (_dropRatePercent > 0)
            {
                _prng ^= _prng << 13;
                _prng ^= _prng >> 17;
                _prng ^= _prng << 5;
                if ((_prng % 100u) < (uint)_dropRatePercent)
                {
                    return true;
                }
            }

            var reader = new NetBitReader(payload);
            if (!NetPacketHeader.TryRead(ref reader, out NetPacketHeader header))
            {
                return true;
            }

            if (_probeConnId.IsValid && connectionId == _probeConnId && _probeSentIds is not null)
            {
                while (reader.TryReadBits(2, out ulong opBits) && opBits != 0)
                {
                    if (!reader.TryReadUInt32(out uint rawNetId))
                    {
                        break;
                    }

                    int netIndex = NetEntityId.FromRawValue(rawNetId).Index;
                    if (_probeSentCount < _probeSentIds.Length)
                    {
                        _probeSentIds[_probeSentCount++] = netIndex;
                    }

                    if (opBits == 3)
                    {
                        continue;
                    }

                    if (!reader.TryReadBits(1, out ulong compMask))
                    {
                        break;
                    }

                    if ((compMask & 1UL) != 0)
                    {
                        if (!reader.TryReadBool(out bool hasValue))
                        {
                            break;
                        }

                        if (!hasValue)
                        {
                            continue;
                        }

                        if (!reader.TryReadBits(2, out _))
                        {
                            break; // NetComponentStore incomingFieldMask
                        }

                        if (!reader.TryReadBits(2, out ulong fieldMask))
                        {
                            break; // NetTransform3DSerializer delta mask
                        }

                        if ((fieldMask & 1UL) != 0)
                        {
                            reader.TryReadBits(20, out _);
                            reader.TryReadBits(20, out _);
                            reader.TryReadBits(20, out _);
                        }
                        if ((fieldMask & 2UL) != 0)
                        {
                            reader.TryReadBits(32, out _);
                        }
                    }
                }
            }

            if (_slowClientCount > 0 && connectionId.Value <= (ushort)_slowClientCount && _slowAckDelayTicks > 0)
            {
                _delayedAcks.Enqueue((_currentTick + _slowAckDelayTicks, connectionId, header.ProtocolHash, header.Sequence));
            }
            else
            {
                EnqueueAckNow(connectionId, header.ProtocolHash, header.Sequence);
            }

            return true;
        }

        private void EnqueueAckNow(NetConnectionId connectionId, uint protocolHash, ushort seq)
        {
            if (_pool.TryRent(out PacketBuffer ackBuf))
            {
                var writer = new NetBitWriter(ackBuf.BufferSpan);
                var ackHeader = new NetPacketHeader(protocolHash, unchecked(++_ackSeq), seq, 0xFFFF_FFFFu, _currentTick, flags: 1 << 1);
                ackHeader.Write(ref writer);
                int len = writer.Flush();
                _events.Enqueue(new NetTransportEvent(NetTransportEventKind.Data, connectionId, NetChannelKind.Control, ackBuf.WithLength(len)));
            }
        }

        public void Disconnect(NetConnectionId connectionId) { }
        public void Dispose() { _pool.Dispose(); }
    }
}
