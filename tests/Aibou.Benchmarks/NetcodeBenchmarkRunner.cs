using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Aibou.Core.Jobs;
using Aibou.Networking;
using Aibou.Networking.Physics;
using Aibou.Physics;
using Aibou.Plugin.Jolt;
using Aibou.World;
using Aibou.World.Networking;

namespace Aibou.Benchmarks;

/// <summary>
/// ADR-0010 Netcode Stress Benchmark Suite (<c>--netcode</c>): measures S1, S2 (single-thread + parallel), S3, S4+S5, S6, S7, S8, and S11 with warmup, exact timing, bandwidth/compression/p99 staleness metrics, and steady-state <see cref="GC.GetAllocatedBytesForCurrentThread"/> checks.
/// </summary>
public static class NetcodeBenchmarkRunner
{
    public static void Run()
    {
        Console.WriteLine("=== Aibou Netcode Benchmark Suite (ADR-0010 Wave 4) ===");
        Console.WriteLine($"Runtime: .NET {Environment.Version} | Cores: {Environment.ProcessorCount} | Release: {!IsDebugBuild()}");
        Console.WriteLine();

        var rows = new List<BenchRow>
        {
            RunS1_BitstreamThroughput(),
            RunS2_PollQuantizeDiff(parallel: false),
            RunS2_PollQuantizeDiff(parallel: true),
            RunS3_SpatialInterestGrid(),
            RunS4S5_Mmo1000x10000(),
            RunS6_ReconciliationReplay(),
            RunS7_LagCompRaycast(),
            RunS8_InProcessTransportThroughput(),
            RunS11_PhysicsCapture2000Bodies(),
        };

        Console.WriteLine("| ID | Scenario | Measured | ADR-0010 Target | Steady Alloc | Status |");
        Console.WriteLine("| --- | --- | --- | --- | --- | --- |");
        foreach (BenchRow r in rows)
        {
            Console.WriteLine($"| {r.Id} | {r.Scenario} | {r.Measured} | {r.Target} | {r.Alloc} | {r.Status} |");
        }
    }

    private static bool IsDebugBuild()
    {
#if DEBUG
        return true;
#else
        return false;
#endif
    }

    // S1: NetBitWriter / NetBitReader mixed-width write + read (>= 1.5 Gbit/s each way, 0 B)
    private static BenchRow RunS1_BitstreamThroughput()
    {
        const int bufferBytes = 64 * 1024;
        const int iterations = 2000;
        const int itemsPerIter = 2048; // ~44 bits each -> ~90,112 bits per iter
        var buffer = new byte[bufferBytes];

        // Warmup
        for (int w = 0; w < 50; w++)
        {
            int bytes = WriteMixed(buffer, itemsPerIter);
            _ = ReadMixed(buffer.AsSpan(0, bytes), itemsPerIter);
        }

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long t0 = Stopwatch.GetTimestamp();
        long totalBitsWritten = 0;
        int lastBytes = 0;
        for (int it = 0; it < iterations; it++)
        {
            lastBytes = WriteMixed(buffer, itemsPerIter);
            totalBitsWritten += (long)lastBytes * 8;
        }
        double writeSec = Stopwatch.GetElapsedTime(t0).TotalSeconds;

        long t1 = Stopwatch.GetTimestamp();
        ulong sink = 0;
        for (int it = 0; it < iterations; it++)
        {
            sink ^= ReadMixed(buffer.AsSpan(0, lastBytes), itemsPerIter);
        }
        double readSec = Stopwatch.GetElapsedTime(t1).TotalSeconds;
        long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        if (sink == 0xDEAD_BEEF_CAFE_BABEUL)
        {
            Console.Write(string.Empty);
        }

        double writeGbps = (totalBitsWritten / writeSec) / 1e9;
        double readGbps = (totalBitsWritten / readSec) / 1e9;
        bool pass = writeGbps >= 1.5 && readGbps >= 1.5 && allocDelta == 0;
        return new BenchRow(
            "S1",
            "NetBitWriter/Reader mixed-width",
            $"W: {writeGbps.ToString("F2", CultureInfo.InvariantCulture)} Gbit/s, R: {readGbps.ToString("F2", CultureInfo.InvariantCulture)} Gbit/s",
            ">= 1.5 Gbit/s each way",
            $"{allocDelta} B",
            pass ? "PASS" : "WARN");
    }

    private static int WriteMixed(byte[] buffer, int count)
    {
        var w = new NetBitWriter(buffer);
        for (int i = 0; i < count; i++)
        {
            w.WriteBool((i & 1) != 0);
            w.WriteBits((uint)(i & 0x7F), 7);
            w.WriteBits((uint)(i & 0xFFF), 12);
            w.WriteBits((uint)(i * 31), 24);
        }
        return w.Flush();
    }

    private static ulong ReadMixed(ReadOnlySpan<byte> data, int count)
    {
        var r = new NetBitReader(data);
        ulong acc = 0;
        for (int i = 0; i < count; i++)
        {
            r.TryReadBool(out bool b);
            r.TryReadBits(7, out ulong v7);
            r.TryReadBits(12, out ulong v12);
            r.TryReadBits(24, out ulong v24);
            acc += (b ? 1UL : 0UL) + v7 + v12 + v24;
        }
        return acc;
    }

    // S2: Poll + quantize + diff, 10,000 entities x 3 replicated components, 30% dirty
    private static BenchRow RunS2_PollQuantizeDiff(bool parallel)
    {
        const int entityCount = 10_000;
        const int dirtyCount = 3_000; // 30% dirty
        const int measureTicks = 120;

        var registry = new NetComponentRegistry();
        registry.Register<NetTransform3D>(new NetTransform3DSerializer());
        registry.Register<BenchHealthComponent>(new BenchHealthSerializer());
        registry.Register<BenchStateComponent>(new BenchStateSerializer());

        using var world = new EntityWorld(maxEntities: 16_384);
        using var jobs = parallel ? new JobScheduler() : null;
        var mgr = new ReplicationManager(
            ReplicationRole.Server,
            registry,
            maxNetEntities: entityCount,
            maxLocalEntities: 16_384,
            maxConnections: 1,
            maxPacketsPerTick: 1,
            baselineRingDepth: 4,
            maxInScopePerConnection: 256)
        {
            JobScheduler = jobs,
        };

        var entities = new EntityId[entityCount];
        var tfTable = world.Table<NetTransform3D>();
        var hpTable = world.Table<BenchHealthComponent>();
        var stTable = world.Table<BenchStateComponent>();

        for (int i = 0; i < entityCount; i++)
        {
            Entity e = world.Spawn();
            entities[i] = e.Id;
            tfTable.Set(e.Id, new NetTransform3D(new Vector3(i * 0.1f, 0f, i * 0.05f), Quaternion.Identity));
            hpTable.Set(e.Id, new BenchHealthComponent(100, 100));
            stTable.Set(e.Id, new BenchStateComponent(1, 0));
            mgr.Replicate(e.Id);
        }

        // Warmup
        for (uint w = 1; w <= 15; w++)
        {
            MutateDirtySubset(tfTable, hpTable, stTable, entities, dirtyCount, w);
            mgr.PollWorld(world, new NetTick(w));
        }

        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        double totalMs = 0;
        for (uint t = 16; t < 16 + measureTicks; t++)
        {
            MutateDirtySubset(tfTable, hpTable, stTable, entities, dirtyCount, t);
            long start = Stopwatch.GetTimestamp();
            mgr.PollWorld(world, new NetTick(t));
            totalMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        long allocDelta = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;

        double avgMs = totalMs / measureTicks;
        double targetMs = parallel ? 0.15 : 0.60;
        bool pass = avgMs <= targetMs && allocDelta == 0;
        return new BenchRow(
            parallel ? "S2-MT" : "S2-ST",
            $"Poll+quantize+diff 10k x 3 (30% dirty, {(parallel ? "parallel" : "1T")})",
            $"{avgMs.ToString("F3", CultureInfo.InvariantCulture)} ms/tick",
            parallel ? "<= 0.15 ms" : "<= 0.60 ms",
            $"{allocDelta} B",
            pass ? "PASS" : "INFO");
    }

    private static void MutateDirtySubset(
        ComponentTable<NetTransform3D> tfTable,
        ComponentTable<BenchHealthComponent> hpTable,
        ComponentTable<BenchStateComponent> stTable,
        EntityId[] entities,
        int dirtyCount,
        uint tick)
    {
        float dx = (tick & 63) * 0.25f;
        for (int i = 0; i < dirtyCount; i++)
        {
            EntityId id = entities[i];
            ref NetTransform3D tf = ref tfTable.GetRef(id);
            tf = new NetTransform3D(new Vector3(tf.Position.X + 0.05f, 0f, dx), Quaternion.Identity);
            ref BenchHealthComponent hp = ref hpTable.GetRef(id);
            hp = new BenchHealthComponent((ushort)((tick + (uint)i) & 1023u), 100);
            ref BenchStateComponent st = ref stTable.GetRef(id);
            st = new BenchStateComponent((byte)(tick & 15u), (ushort)i);
        }
    }

    // S3: SpatialInterestGrid update, 10,000 movers, 64 m cells (<= 0.25 ms, 0 B)
    private static BenchRow RunS3_SpatialInterestGrid()
    {
        const int movers = 10_000;
        const int measureSteps = 500;
        var grid = new SpatialInterestGrid(maxObjects: movers, cellSize: 64f);
        var xs = new float[movers];
        var zs = new float[movers];
        var vxs = new float[movers];
        var vzs = new float[movers];
        var rng = new Random(10101);

        for (int i = 0; i < movers; i++)
        {
            xs[i] = (float)((rng.NextDouble() * 4000.0) - 2000.0);
            zs[i] = (float)((rng.NextDouble() * 4000.0) - 2000.0);
            vxs[i] = (float)((rng.NextDouble() * 4.0) - 2.0);
            vzs[i] = (float)((rng.NextDouble() * 4.0) - 2.0);
            grid.UpdatePosition(i, xs[i], zs[i]);
        }

        // Warmup
        for (int w = 0; w < 20; w++)
        {
            for (int i = 0; i < movers; i++)
            {
                xs[i] += vxs[i];
                zs[i] += vzs[i];
                grid.UpdatePosition(i, xs[i], zs[i]);
            }
        }

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int s = 0; s < measureSteps; s++)
        {
            for (int i = 0; i < movers; i++)
            {
                xs[i] += vxs[i];
                zs[i] += vzs[i];
                grid.UpdatePosition(i, xs[i], zs[i]);
            }
        }
        double avgMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds / measureSteps;
        long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

        bool pass = avgMs <= 0.25 && allocDelta == 0;
        return new BenchRow(
            "S3",
            "SpatialInterestGrid 10k movers (64m cells)",
            $"{avgMs.ToString("F3", CultureInfo.InvariantCulture)} ms/step",
            "<= 0.25 ms",
            $"{allocDelta} B",
            pass ? "PASS" : "INFO");
    }

    // S4 + S5: 1,000 connections x 10,000 entities, 30 Hz send, 64 kbit/s per client (~267 B/packet)
    private static BenchRow RunS4S5_Mmo1000x10000()
    {
        const int connCount = 1_000;
        const int entityCount = 10_000;
        const int budgetBytesPerPacket = 267; // 64 kbit/s at 30 Hz
        const int measureTicks = 30; // 1 full simulated second at 30 Hz

        var registry = new NetComponentRegistry();
        registry.Register<NetTransform3D>(new NetTransform3DSerializer());

        using var world = new EntityWorld(maxEntities: 16_384);
        using var jobs = new JobScheduler();
        var grid = new SpatialInterestGrid(maxObjects: entityCount, cellSize: 64f);
        var filter = new SpatialInterestFilter(grid, maxConnections: connCount, maxTrackedPerConnection: 384, frameCountBeforeCulling: 4);
        var priority = new NetPriorityAccumulator(maxConnections: connCount, maxTrackedPerConnection: 384);

        var serverMgr = new ReplicationManager(
            ReplicationRole.Server,
            registry,
            maxNetEntities: entityCount,
            maxLocalEntities: 16_384,
            maxConnections: connCount,
            maxPacketsPerTick: 1,
            baselineRingDepth: 4,
            maxInScopePerConnection: 384)
        {
            InterestFilter = filter,
            PriorityAccumulator = priority,
            JobScheduler = jobs,
        };

        using var transport = new NullSinkTransport(connCount);
        serverMgr.ProcessTransportEvents(transport, world);

        var rng = new Random(2026);
        var entities = new EntityId[entityCount];
        var netIndices = new int[entityCount];
        var tfTable = world.Table<NetTransform3D>();

        // Distribute 10,000 entities across 1000m x 1000m arena (~200 entities inside r=80m view circle).
        for (int i = 0; i < entityCount; i++)
        {
            float x = (float)(rng.NextDouble() * 1000.0);
            float z = (float)(rng.NextDouble() * 1000.0);
            Entity e = world.Spawn();
            entities[i] = e.Id;
            tfTable.Set(e.Id, new NetTransform3D(new Vector3(x, 0f, z), Quaternion.Identity));
            NetEntityId netId = serverMgr.Replicate(e.Id);
            netIndices[i] = netId.Index;
            grid.UpdatePosition(netId.Index, x, z);
        }

        var connViews = new NetConnectionView[connCount];
        long totalRelevantAcrossConns = 0;
        int[] queryScratch = new int[512];
        for (int c = 1; c <= connCount; c++)
        {
            var cid = new NetConnectionId((uint)c);
            float vx = c == 1 ? 500f : (float)(rng.NextDouble() * 1000.0);
            float vz = c == 1 ? 500f : (float)(rng.NextDouble() * 1000.0);
            var view = new NetConnectionView(cid, vx, vz, viewRadius: 80f);
            connViews[c - 1] = view;
            serverMgr.SetConnectionView(cid, in view);
            totalRelevantAcrossConns += grid.QueryRadius(vx, vz, 80f, queryScratch);
        }

        double avgRelevantPerConn = (double)totalRelevantAcrossConns / connCount;

        // Warmup phase 1 (unbudgeted with ack loopback) so all ~200 in-scope entities per connection
        // transition WaitOnCreateAck -> Created before measuring steady-state delta compression.
        uint tick = 1;
        for (int w = 0; w < 25; w++, tick++)
        {
            serverMgr.FlushTick(world, transport, new NetTick(tick));
            serverMgr.ProcessTransportEvents(transport, world);
        }

        // Apply 64 kbit/s per-client budget (267 B/packet @ 30 Hz) and run steady-state warmup.
        for (int c = 1; c <= connCount; c++)
        {
            serverMgr.SetConnectionBitBudget(new NetConnectionId((uint)c), budgetBytesPerPacket * 8);
        }

        for (int w = 0; w < 10; w++, tick++)
        {
            MoveBots(tfTable, grid, entities, netIndices, tick);
            serverMgr.FlushTick(world, transport, new NetTick(tick));
            serverMgr.ProcessTransportEvents(transport, world);
        }

        // Track dirty -> sent staleness for nearby movers (within 40m of probe client #1).
        var dirtyAtTick = new uint[entityCount];
        var stalenessSamples = new int[4096];
        int stalenessCount = 0;
        transport.EnableProbe(probeConnId: new NetConnectionId(1), maxNetEntities: entityCount);

        long bytesBefore = serverMgr.TotalBytesSent;
        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        double totalTickMs = 0;

        for (int m = 0; m < measureTicks; m++, tick++)
        {
            MoveBots(tfTable, grid, entities, netIndices, tick, dirtyAtTick, probeViewX: 500f, probeViewZ: 500f, probeNearRadiusSq: 40f * 40f);

            long start = Stopwatch.GetTimestamp();
            serverMgr.ProcessTransportEvents(transport, world);
            serverMgr.FlushTick(world, transport, new NetTick(tick));
            totalTickMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds;

            // Collect staleness samples for probe client #1's nearby movers sent on this tick.
            ReadOnlySpan<int> sentIds = transport.DrainProbeSentEntities();
            for (int s = 0; s < sentIds.Length; s++)
            {
                int idx = sentIds[s];
                uint dt = dirtyAtTick[idx];
                if (dt != 0u && stalenessCount < stalenessSamples.Length)
                {
                    stalenessSamples[stalenessCount++] = (int)(tick - dt);
                    dirtyAtTick[idx] = 0u;
                }
            }
        }

        long allocDelta = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;
        long bytesSent = serverMgr.TotalBytesSent - bytesBefore;

        double avgTickMs = totalTickMs / measureTicks;
        double meanBytesPerClientPerSec = (double)bytesSent / connCount; // 30 ticks = 1 sec
        double totalEgressMbps = (bytesSent * 8.0) / 1e6;

        // Honest naive full-state baseline over each connection's relevant set (~200 entities x 28 B x 30 Hz).
        double naiveRelevantBytesPerSec = connCount * avgRelevantPerConn * 28.0 * 30.0;
        double compressionRatio = bytesSent > 0 ? naiveRelevantBytesPerSec / bytesSent : 0.0;

        int p99Staleness = 0;
        if (stalenessCount > 0)
        {
            Array.Sort(stalenessSamples, 0, stalenessCount);
            int p99Idx = Math.Clamp((int)Math.Ceiling(stalenessCount * 0.99) - 1, 0, stalenessCount - 1);
            p99Staleness = stalenessSamples[p99Idx];
        }

        bool pass = avgTickMs <= 10.0 &&
                    meanBytesPerClientPerSec <= 8240.0 &&
                    compressionRatio >= 10.0 &&
                    p99Staleness <= 2 &&
                    allocDelta == 0;
        return new BenchRow(
            "S4+S5",
            "MMO 1,000 conns x 10,000 entities @ 30Hz",
            $"{avgTickMs.ToString("F2", CultureInfo.InvariantCulture)} ms/tick | {(meanBytesPerClientPerSec * 8.0 / 1000.0).ToString("F1", CultureInfo.InvariantCulture)} kbps/c | {totalEgressMbps.ToString("F1", CultureInfo.InvariantCulture)} Mbps | {compressionRatio.ToString("F1", CultureInfo.InvariantCulture)}x | p99={p99Staleness}t",
            "<= 10 ms | <= 64 kbps/c | >= 10x | p99<=2t",
            $"{allocDelta / measureTicks} B/tick",
            pass ? "PASS" : "INFO");
    }

    private static void MoveBots(
        ComponentTable<NetTransform3D> tfTable,
        SpatialInterestGrid grid,
        EntityId[] entities,
        int[] netIndices,
        uint tick,
        uint[]? dirtyAtTick = null,
        float probeViewX = 0f,
        float probeViewZ = 0f,
        float probeNearRadiusSq = 0f)
    {
        // 10% of bots move each 30 Hz tick (~20 moving bots per client's 200-entity relevant set).
        int start = (int)((tick % 10u) * 1000u);
        for (int i = start; i < start + 1000; i++)
        {
            ref NetTransform3D tf = ref tfTable.GetRef(entities[i]);
            float nx = (tf.Position.X + 0.5f) % 1000f;
            float nz = (tf.Position.Z + 0.25f) % 1000f;
            tf = new NetTransform3D(new Vector3(nx, 0f, nz), Quaternion.Identity);
            int netIdx = netIndices[i];
            grid.UpdatePosition(netIdx, nx, nz);

            if (dirtyAtTick is not null && dirtyAtTick[netIdx] == 0u)
            {
                float dx = nx - probeViewX;
                float dz = nz - probeViewZ;
                if ((dx * dx) + (dz * dz) <= probeNearRadiusSq)
                {
                    dirtyAtTick[netIdx] = tick;
                }
            }
        }
    }

    // S6: Reconciliation replay, 16 ticks, local character (<= 0.3 ms, 0 B)
    private static BenchRow RunS6_ReconciliationReplay()
    {
        const int measureIters = 10_000;
        var sim = new BenchCharacterSim();
        var controller = new PredictionController<BenchMoveInput, BenchCharState>(sim, fixedDeltaTime: 1f / 60f, capacity: 128);

        var input = new BenchMoveInput(1f, 0.5f);
        uint tick = 1;
        for (int i = 0; i < 32; i++)
        {
            controller.PredictTick(new NetTick(tick++), in input);
        }

        // Warmup
        for (int w = 0; w < 200; w++)
        {
            var serverState = new BenchCharState(new Vector3(w * 0.1f, 0f, 0f), new Vector3(1f, 0f, 0f));
            controller.Reconcile(new NetTick(tick - 16u), in serverState);
        }

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < measureIters; i++)
        {
            var serverState = new BenchCharState(new Vector3(i * 0.01f, 0f, 0f), new Vector3(1f, 0f, 0f));
            controller.Reconcile(new NetTick(tick - 16u), in serverState);
        }
        double avgMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds / measureIters;
        long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

        bool pass = avgMs <= 0.30 && allocDelta == 0;
        return new BenchRow(
            "S6",
            "Reconciliation replay (16 ticks)",
            $"{(avgMs * 1000.0).ToString("F2", CultureInfo.InvariantCulture)} us ({avgMs.ToString("F4", CultureInfo.InvariantCulture)} ms)",
            "<= 0.30 ms",
            $"{allocDelta} B",
            pass ? "PASS" : "INFO");
    }

    // S7: Lag-comp raycast, 64 players, 200 ms rewind (<= 15 us per shot, 0 B)
    private static BenchRow RunS7_LagCompRaycast()
    {
        const int players = 64;
        const int measureShots = 50_000;
        var comp = new LagCompensator(historyCapacity: 64, maxEntitiesPerTick: players, maxUnlagTicks: 15);

        for (uint t = 1; t <= 32; t++)
        {
            comp.BeginTick(new NetTick(t));
            for (int p = 0; p < players; p++)
            {
                var pos = new Vector3((p % 8) * 4f + (t * 0.05f), 1f, (p / 8) * 4f);
                var hb = new HitboxSnapshot(new NetEntityId(p + 1, 1), pos, 0.5f);
                comp.TryRecordHitbox(new NetTick(t), in hb);
            }
        }

        var origin = new Vector3(-5f, 1f, 12f);
        var dir = Vector3.UnitX;

        // Warmup
        for (int w = 0; w < 500; w++)
        {
            comp.RaycastRewound(new NetTick(32), new NetTick(20), origin, dir, 100f, out _);
        }

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        int hits = 0;
        for (int s = 0; s < measureShots; s++)
        {
            if (comp.RaycastRewound(new NetTick(32), new NetTick(20), origin, dir, 100f, out _))
            {
                hits++;
            }
        }
        double avgUs = (Stopwatch.GetElapsedTime(start).TotalMicroseconds) / measureShots;
        long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        if (hits == -1)
        {
            Console.Write(string.Empty);
        }

        bool pass = avgUs <= 15.0 && allocDelta == 0;
        return new BenchRow(
            "S7",
            "Lag-comp raycast (64 players, 200ms rewind)",
            $"{avgUs.ToString("F2", CultureInfo.InvariantCulture)} us/shot",
            "<= 15.0 us/shot",
            $"{allocDelta} B",
            pass ? "PASS" : "INFO");
    }

    // S8: InProcessNetTransport 1,200 B packets (>= 2M packets/s, 0 B)
    private static BenchRow RunS8_InProcessTransportThroughput()
    {
        const int batch = 256;
        const int rounds = 2_000; // 512,000 packets
        (InProcessNetTransport server, InProcessNetTransport client) = InProcessNetTransport.CreatePair(ringCapacity: 1024, poolCapacity: 1024);
        using var _s = server;
        using var _c = client;

        // Drain initial connect events
        while (server.TryPollEvent(out _))
        { }
        while (client.TryPollEvent(out _))
        { }

        var payload = new byte[1200];
        var connId = new NetConnectionId(1);

        // Warmup
        for (int r = 0; r < 20; r++)
        {
            for (int i = 0; i < batch; i++)
            {
                client.TrySend(connId, NetChannelKind.Unreliable, payload);
            }

            while (server.TryPollEvent(out NetTransportEvent ev))
            {
                ev.Packet.Release();
            }
        }

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        long received = 0;
        for (int r = 0; r < rounds; r++)
        {
            for (int i = 0; i < batch; i++)
            {
                client.TrySend(connId, NetChannelKind.Unreliable, payload);
            }
            while (server.TryPollEvent(out NetTransportEvent ev))
            {
                ev.Packet.Release();
                received++;
            }
        }
        double sec = Stopwatch.GetElapsedTime(start).TotalSeconds;
        long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

        double mPps = (received / sec) / 1e6;
        bool pass = mPps >= 2.0 && allocDelta == 0;
        return new BenchRow(
            "S8",
            "InProcessNetTransport 1,200 B packets",
            $"{mPps.ToString("F2", CultureInfo.InvariantCulture)}M pkt/s",
            ">= 2.0M pkt/s",
            $"{allocDelta} B",
            pass ? "PASS" : "INFO");
    }

    // S11: Server capture: ReadBodyStates + quantize + diff for 2,000 dynamic bodies (500 awake) (<= 0.4 ms, 1 interop call/batch)
    private static BenchRow RunS11_PhysicsCapture2000Bodies()
    {
        const int totalBodies = 2_000;
        const int awakeBodies = 500;
        const int measureTicks = 120;

        using var physics = new JoltPhysicsWorld3D();
        using var world = new EntityWorld(maxEntities: 4096);
        var rbTable = world.Table<RigidBody3DData>();
        var netBodyTable = world.Table<NetBodyState>();

        // Floor so sleeping bodies stay asleep
        physics.CreateBody(RigidBody3DDesc.StaticBox(
            new Vector3(0f, -1f, 0f),
            new Vector3(500f, 1f, 500f)));

        for (int i = 0; i < totalBodies; i++)
        {
            bool awake = i < awakeBodies;
            float x = (i % 50) * 3f - 75f;
            float z = (i / 50) * 3f - 60f;
            float y = awake ? 5f + (i % 5) : 0.5f;

            PhysicsBodyHandle handle = physics.CreateBody(RigidBody3DDesc.DynamicBox(
                new Vector3(x, y, z),
                new Vector3(0.5f, 0.5f, 0.5f)));

            if (!awake)
            {
                physics.DeactivateBody(handle);
            }

            Entity e = world.Spawn();
            rbTable.Set(e.Id, new RigidBody3DData(handle, BodyMotionType.Dynamic));
            netBodyTable.Set(e.Id, default);
        }

        var captureSystem = new PhysicsReplicationCaptureSystem(physics);

        // Warmup
        for (int w = 0; w < 10; w++)
        {
            captureSystem.Execute(world, 1f / 60f);
        }

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int t = 0; t < measureTicks; t++)
        {
            captureSystem.Execute(world, 1f / 60f);
        }
        double avgMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds / measureTicks;
        long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

        bool pass = avgMs <= 0.40 && allocDelta == 0;
        return new BenchRow(
            "S11",
            "Physics capture 2,000 bodies (500 awake)",
            $"{avgMs.ToString("F3", CultureInfo.InvariantCulture)} ms/tick",
            "<= 0.40 ms",
            $"{allocDelta} B",
            pass ? "PASS" : "INFO");
    }

    private readonly record struct BenchRow(string Id, string Scenario, string Measured, string Target, string Alloc, string Status);

    private readonly record struct BenchHealthComponent(ushort Current, ushort Max);

    private readonly record struct BenchStateComponent(byte Mode, ushort Flags);

    private sealed class BenchHealthSerializer : INetComponentSerializer<BenchHealthComponent>
    {
        public string TypeName => "BenchHealth";
        public int FieldCount => 2;

        public void Quantize(in BenchHealthComponent source, out BenchHealthComponent quantized) => quantized = source;

        public ulong ComputeChangeMask(in BenchHealthComponent current, in BenchHealthComponent baseline)
        {
            ulong m = 0;
            if (current.Current != baseline.Current)
            {
                m |= 1UL;
            }

            if (current.Max != baseline.Max)
            {
                m |= 2UL;
            }

            return m;
        }

        public void WriteDelta(ref NetBitWriter writer, in BenchHealthComponent current, in BenchHealthComponent baseline, ulong changeMask)
        {
            _ = baseline;
            writer.WriteBits(changeMask, 2);
            if ((changeMask & 1UL) != 0)
            {
                writer.WriteBits(current.Current, 10);
            }

            if ((changeMask & 2UL) != 0)
            {
                writer.WriteBits(current.Max, 10);
            }
        }

        public bool TryReadDelta(ref NetBitReader reader, in BenchHealthComponent baseline, out BenchHealthComponent result)
        {
            if (!reader.TryReadBits(2, out ulong changeMask))
            {
                result = default;
                return false;
            }
            ushort cur = baseline.Current;
            ushort max = baseline.Max;
            if ((changeMask & 1UL) != 0)
            {
                if (!reader.TryReadBits(10, out ulong v))
                {
                    result = default;
                    return false;
                }
                cur = (ushort)v;
            }
            if ((changeMask & 2UL) != 0)
            {
                if (!reader.TryReadBits(10, out ulong v))
                {
                    result = default;
                    return false;
                }
                max = (ushort)v;
            }
            result = new BenchHealthComponent(cur, max);
            return true;
        }
    }

    private sealed class BenchStateSerializer : INetComponentSerializer<BenchStateComponent>
    {
        public string TypeName => "BenchState";
        public int FieldCount => 2;

        public void Quantize(in BenchStateComponent source, out BenchStateComponent quantized) => quantized = source;

        public ulong ComputeChangeMask(in BenchStateComponent current, in BenchStateComponent baseline)
        {
            ulong m = 0;
            if (current.Mode != baseline.Mode)
            {
                m |= 1UL;
            }

            if (current.Flags != baseline.Flags)
            {
                m |= 2UL;
            }

            return m;
        }

        public void WriteDelta(ref NetBitWriter writer, in BenchStateComponent current, in BenchStateComponent baseline, ulong changeMask)
        {
            _ = baseline;
            writer.WriteBits(changeMask, 2);
            if ((changeMask & 1UL) != 0)
            {
                writer.WriteBits(current.Mode, 4);
            }

            if ((changeMask & 2UL) != 0)
            {
                writer.WriteUInt16(current.Flags);
            }
        }

        public bool TryReadDelta(ref NetBitReader reader, in BenchStateComponent baseline, out BenchStateComponent result)
        {
            if (!reader.TryReadBits(2, out ulong changeMask))
            {
                result = default;
                return false;
            }
            byte mode = baseline.Mode;
            ushort flags = baseline.Flags;
            if ((changeMask & 1UL) != 0)
            {
                if (!reader.TryReadBits(4, out ulong v))
                {
                    result = default;
                    return false;
                }
                mode = (byte)v;
            }
            if ((changeMask & 2UL) != 0)
            {
                if (!reader.TryReadUInt16(out flags))
                {
                    result = default;
                    return false;
                }
            }
            result = new BenchStateComponent(mode, flags);
            return true;
        }
    }

    private readonly record struct BenchMoveInput(float MoveX, float MoveZ);

    private readonly record struct BenchCharState(Vector3 Position, Vector3 Velocity);

    private sealed class BenchCharacterSim : IPredictedSimulation<BenchMoveInput, BenchCharState>
    {
        public void Step(in BenchCharState currentState, in BenchMoveInput input, float fixedDeltaTime, out BenchCharState nextState)
        {
            var vel = new Vector3(input.MoveX * 6f, 0f, input.MoveZ * 6f);
            nextState = new BenchCharState(currentState.Position + (vel * fixedDeltaTime), vel);
        }

        public void QuantizeState(in BenchCharState state, out BenchCharState quantized) => quantized = state;

        public bool AreStatesWithinTolerance(in BenchCharState predicted, in BenchCharState authoritative, out Vector3 positionError, out Quaternion rotationError)
        {
            positionError = predicted.Position - authoritative.Position;
            rotationError = Quaternion.Identity;
            return positionError.LengthSquared() < 1e-6f;
        }
    }

    private sealed class NullSinkTransport : INetTransport
    {
        private readonly Queue<NetTransportEvent> _connectEvents = new();
        private readonly PacketBufferPool _pool;
        private readonly NetTransportEvent[] _ackRing;
        private readonly int _ackMask;
        private int _ackHead;
        private int _ackTail;
        private ushort _ackSeq;

        private NetConnectionId _probeConnId;
        private int _maxNetEntities;
        private readonly int[] _probeSent = new int[512];
        private int _probeSentCount;
        private readonly NetTransform3DSerializer _probeSerializer = new();

        public NullSinkTransport(int clientCount)
        {
            int cap = 1;
            while (cap < clientCount * 2)
            {
                cap <<= 1;
            }

            _pool = new PacketBufferPool(cap, bufferSize: 64);
            _ackRing = new NetTransportEvent[cap];
            _ackMask = cap - 1;

            for (uint i = 1; i <= (uint)clientCount; i++)
            {
                _connectEvents.Enqueue(new NetTransportEvent(NetTransportEventKind.Connected, new NetConnectionId(i)));
            }
        }

        public void EnableProbe(NetConnectionId probeConnId, int maxNetEntities)
        {
            _probeConnId = probeConnId;
            _maxNetEntities = maxNetEntities;
            _probeSentCount = 0;
        }

        public ReadOnlySpan<int> DrainProbeSentEntities()
        {
            int count = _probeSentCount;
            _probeSentCount = 0;
            return _probeSent.AsSpan(0, count);
        }

        public bool IsServer => true;
        public PacketBufferPool BufferPool => _pool;

        public bool TryPollEvent(out NetTransportEvent transportEvent)
        {
            if (_connectEvents.TryDequeue(out transportEvent))
            {
                return true;
            }

            if (_ackTail != _ackHead)
            {
                transportEvent = _ackRing[_ackTail & _ackMask];
                _ackTail++;
                return true;
            }

            transportEvent = default;
            return false;
        }

        public bool TrySend(NetConnectionId connectionId, NetChannelKind channel, ReadOnlySpan<byte> payload)
        {
            _ = channel;
            var reader = new NetBitReader(payload);
            if (!NetPacketHeader.TryRead(ref reader, out NetPacketHeader header))
            {
                return true;
            }

            // Enqueue synthetic ack-only packet so ReplicationManager promotes baselines and transitions WaitOnCreateAck -> Created.
            if (((_ackHead - _ackTail) < _ackRing.Length) && _pool.TryRent(out PacketBuffer ackBuf))
            {
                var writer = new NetBitWriter(ackBuf.BufferSpan);
                var ackHeader = new NetPacketHeader(
                    header.ProtocolHash,
                    unchecked(++_ackSeq),
                    header.Sequence,
                    0xFFFF_FFFFu,
                    header.Tick,
                    flags: 1 << 1); // FlagAckOnly
                ackHeader.Write(ref writer);
                int len = writer.Flush();
                _ackRing[_ackHead & _ackMask] = new NetTransportEvent(
                    NetTransportEventKind.Data,
                    connectionId,
                    NetChannelKind.Control,
                    ackBuf.WithLength(len));
                _ackHead++;
            }

            // On the probe connection, decode which entity indices were sent in this packet for p99 staleness measurement.
            if (_probeConnId.IsValid && connectionId == _probeConnId && (header.Flags & 1) != 0)
            {
                NetTransform3D zero = default;
                while (reader.TryReadBits(2, out ulong opBits) && opBits != 0)
                {
                    if (!reader.TryReadUInt32(out uint rawNetId))
                    {
                        break;
                    }

                    NetEntityId netId = NetEntityId.FromRawValue(rawNetId);
                    if (opBits == 3)
                    {
                        continue; // OpDestroy
                    }

                    if (!reader.TryReadBits(1, out ulong compMask))
                    {
                        break;
                    }

                    if ((compMask & 1UL) != 0)
                    {
                        if (!reader.TryReadBool(out bool hasCur))
                        {
                            break;
                        }

                        if (hasCur)
                        {
                            if (!reader.TryReadBits(_probeSerializer.FieldCount, out _))
                            {
                                break;
                            }

                            if (!_probeSerializer.TryReadDelta(ref reader, in zero, out _))
                            {
                                break;
                            }
                        }
                    }

                    if (netId.IsValid && netId.Index < _maxNetEntities && _probeSentCount < _probeSent.Length)
                    {
                        _probeSent[_probeSentCount++] = netId.Index;
                    }
                }
            }

            return true;
        }

        public void Disconnect(NetConnectionId connectionId) => _ = connectionId;

        public void Dispose()
        {
            while (_ackTail != _ackHead)
            {
                NetTransportEvent ev = _ackRing[_ackTail & _ackMask];
                _ackTail++;
                if (ev.Kind == NetTransportEventKind.Data)
                {
                    ev.Packet.Release();
                }
            }

            _pool.Dispose();
        }
    }
}
