using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Numerics;
using Aibou.Core.Jobs;
using Aibou.Networking;
using Aibou.World;
using Aibou.World.Networking;

namespace Aibou.Benchmarks;

/// <summary>
/// Production single-server netcode benchmark suite:
/// (A) Decoupled simulation vs snapshot frequency matrix (64p x 5k up to 120 Hz),
/// (B) Real <see cref="UdpNetTransport"/> loopback benchmarks (Plaintext vs ChaCha20Poly1305 AEAD),
/// (C) Headless authoritative multiplayer arena soak with 16 automated bot clients over real UDP+AEAD.
/// </summary>
public static class NetcodeProductionBenchmarkRunner
{
    private readonly record struct FrequencyTier(
        string Label,
        int SimHz,
        int SnapHz,
        double TickBudgetMs);

    private readonly record struct FrequencyRow(
        string Label,
        double TickBudgetMs,
        double MeanTickMs,
        double P99TickMs,
        double BudgetPct,
        double KbpsPerClient,
        long SteadyAllocBytesPerTick,
        int VerifiedEntities);

    private readonly record struct UdpRow(
        string Mode,
        int Clients,
        double PacketsPerSec,
        double MeanTickMs,
        double P99TickMs,
        int WireOverheadBytes,
        long SteadyAllocBytesPerTick,
        double WorkingSetMb,
        double GcHeapMb,
        long RejectedPackets,
        int VerifiedEntities);

    public static void Run()
    {
        Console.WriteLine("=== Aibou Production Netcode Benchmark Suite ===");
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Runtime: .NET {Environment.Version} | Cores: {Environment.ProcessorCount} | Release: {!IsDebugBuild()}"));
        Console.WriteLine();

        RunFrequencyMatrix();
        Console.WriteLine();
        RunUdpLoopbackComparison();
        Console.WriteLine();
        RunArenaSoak(durationSeconds: 5);
    }

    public static void RunArenaSoak(int durationSeconds = 5)
    {
        if (durationSeconds < 1)
        {
            durationSeconds = 1;
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"## Part C: Authoritative Multiplayer Arena Soak (16 Bot Clients, Real UDP + ChaCha20Poly1305 AEAD, {durationSeconds}s)"));
        Console.WriteLine();

        const int botCount = 16;
        const int simHz = 60;
        const int snapEveryTicks = 2; // 30 Hz snapshots
        const float dt = 1f / simHz;
        const float arenaHalf = 40f;
        const int maxEntities = 256;

        byte[] psk = CreateDeterministicKey();

        var registry = new NetComponentRegistry();
        registry.Register<NetTransform3D>(new NetTransform3DSerializer());

        using var serverWorld = new EntityWorld(maxEntities: maxEntities);
        using var serverJobs = new JobScheduler();
        var serverMgr = new ReplicationManager(
            ReplicationRole.Server,
            registry,
            maxNetEntities: maxEntities,
            maxLocalEntities: maxEntities,
            maxConnections: botCount,
            maxPacketsPerTick: 2,
            baselineRingDepth: 4,
            maxInScopePerConnection: maxEntities)
        {
            JobScheduler = serverJobs,
        };

        var serverPool = new PacketBufferPool(capacity: 2048);
        using var serverTransport = UdpNetTransport.CreateServer(
            IPAddress.Loopback,
            port: 0,
            new UdpNetTransportOptions
            {
                MaxConnections = botCount,
                ConnectToken = 0xA1B0_9001u,
                EncryptionKey = psk,
                BufferPool = serverPool,
                TimeoutSeconds = 30.0,
                HeartbeatIntervalSeconds = 2.0,
            });

        int serverPort = serverTransport.LocalPort;
        var lagComp = new LagCompensator(historyCapacity: 64, maxEntitiesPerTick: botCount, maxUnlagTicks: 15);
        var sim = new ArenaSimulation(arenaHalf);

        var clients = new ArenaBotClient[botCount];
        try
        {
            for (int i = 0; i < botCount; i++)
            {
                clients[i] = new ArenaBotClient(i, serverPort, psk, registry, sim, dt, maxEntities);
            }

            // Complete real UDP + AEAD handshakes for all 16 bots.
            WaitForAllHandshakes(serverTransport, serverMgr, serverWorld, clients);

            var serverTf = serverWorld.Table<NetTransform3D>();
            var botEntityIds = new EntityId[botCount];
            var botNetIds = new NetEntityId[botCount];
            var botStates = new ArenaState[botCount];
            var botHealth = new int[botCount];
            var botRespawnTicks = new int[botCount];
            var botAlive = new bool[botCount];

            for (int i = 0; i < botCount; i++)
            {
                SpawnArenaBot(
                    i,
                    serverWorld,
                    serverTf,
                    serverMgr,
                    botEntityIds,
                    botNetIds,
                    botStates,
                    botHealth,
                    botAlive,
                    arenaHalf);
                clients[i].Prediction.Initialize(new NetTick(1), in botStates[i]);
            }

            // Warmup phase: establish initial spawns and baselines before measuring steady-state allocs.
            uint tick = 1;
            const int warmupTicks = 30;
            for (int w = 0; w < warmupTicks; w++, tick++)
            {
                StepArenaTick(
                    tick,
                    dt,
                    snapEveryTicks,
                    arenaHalf,
                    sim,
                    serverWorld,
                    serverTf,
                    serverMgr,
                    serverTransport,
                    lagComp,
                    clients,
                    botEntityIds,
                    botNetIds,
                    botStates,
                    botHealth,
                    botRespawnTicks,
                    botAlive,
                    ref UnsafeCounters.DiscardShots,
                    ref UnsafeCounters.DiscardHits,
                    ref UnsafeCounters.DiscardElims,
                    ref UnsafeCounters.DiscardRespawns,
                    ref UnsafeCounters.DiscardInvalid);
            }

            serverMgr.ResetQualityMetrics();
            for (int i = 0; i < botCount; i++)
            {
                clients[i].Prediction.ResetTelemetry();
            }

            long shotsFired = 0;
            long lagCompHits = 0;
            long eliminations = 0;
            long respawns = 0;
            long invalidStates = 0;
            long measuredTicks = 0;
            long steadyAllocBefore = 0;
            long steadyAllocTicks = 0;

            var sw = Stopwatch.StartNew();
            long targetMs = durationSeconds * 1000L;
            var tickTimesMs = new double[Math.Max(1024, durationSeconds * simHz * 4)];
            int tickSampleCount = 0;

            while (sw.ElapsedMilliseconds < targetMs)
            {
                if (measuredTicks == 15)
                {
                    steadyAllocBefore = GC.GetTotalAllocatedBytes(precise: true);
                    steadyAllocTicks = 0;
                }

                long t0 = Stopwatch.GetTimestamp();
                StepArenaTick(
                    tick++,
                    dt,
                    snapEveryTicks,
                    arenaHalf,
                    sim,
                    serverWorld,
                    serverTf,
                    serverMgr,
                    serverTransport,
                    lagComp,
                    clients,
                    botEntityIds,
                    botNetIds,
                    botStates,
                    botHealth,
                    botRespawnTicks,
                    botAlive,
                    ref shotsFired,
                    ref lagCompHits,
                    ref eliminations,
                    ref respawns,
                    ref invalidStates);
                double tickMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                if (tickSampleCount < tickTimesMs.Length)
                {
                    tickTimesMs[tickSampleCount++] = tickMs;
                }
                measuredTicks++;
                if (measuredTicks > 15)
                {
                    steadyAllocTicks++;
                }

                // Light pacing so the soak spans the requested duration at realistic 60 Hz cadence.
                double targetElapsedMs = measuredTicks * (1000.0 / simHz);
                double remainingMs = targetElapsedMs - sw.Elapsed.TotalMilliseconds;
                if (remainingMs >= 2.0)
                {
                    Thread.Sleep(1);
                }
            }

            long steadyAllocDelta = steadyAllocTicks > 0
                ? GC.GetTotalAllocatedBytes(precise: true) - steadyAllocBefore
                : 0L;
            long allocPerTick = steadyAllocTicks > 0 ? steadyAllocDelta / steadyAllocTicks : 0L;

            // Respawn any temporarily dead bots, then settle and verify 0 leaked entities across all clients.
            for (int i = 0; i < botCount; i++)
            {
                if (!botAlive[i])
                {
                    SpawnArenaBot(
                        i,
                        serverWorld,
                        serverTf,
                        serverMgr,
                        botEntityIds,
                        botNetIds,
                        botStates,
                        botHealth,
                        botAlive,
                        arenaHalf);
                    respawns++;
                }
            }

            for (int settle = 0; settle < 24; settle++, tick++)
            {
                PumpUdpNetwork(serverTransport, serverMgr, serverWorld, clients, new NetTick(tick), sendSnapshots: true);
                Thread.Sleep(1);
            }

            long totalRejectedAead = serverTransport.RejectedPacketCount;
            long totalMispredictions = 0;
            float maxCorrectionMeters = 0f;
            int leakedEntities = 0;

            for (int i = 0; i < botCount; i++)
            {
                totalRejectedAead += clients[i].Transport.RejectedPacketCount;
                totalMispredictions += clients[i].Prediction.MispredictionCount;
                if (clients[i].Prediction.MaxCorrectionMagnitude > maxCorrectionMeters)
                {
                    maxCorrectionMeters = clients[i].Prediction.MaxCorrectionMagnitude;
                }

                int clientMapped = clients[i].Manager.EntityMap.Count;
                if (clientMapped != serverMgr.EntityMap.Count)
                {
                    leakedEntities += Math.Abs(clientMapped - serverMgr.EntityMap.Count);
                }
            }

            if (invalidStates != 0)
            {
                throw new InvalidOperationException($"Arena soak detected {invalidStates} invalid authoritative states.");
            }

            if (totalRejectedAead != 0)
            {
                throw new InvalidOperationException($"Arena soak detected {totalRejectedAead} rejected AEAD packets.");
            }

            if (leakedEntities != 0)
            {
                throw new InvalidOperationException($"Arena soak detected {leakedEntities} leaked/mismatched client entities.");
            }

            Array.Sort(tickTimesMs, 0, tickSampleCount);
            double meanMs = 0;
            for (int i = 0; i < tickSampleCount; i++)
            {
                meanMs += tickTimesMs[i];
            }
            meanMs /= Math.Max(1, tickSampleCount);
            double p99Ms = tickSampleCount > 0
                ? tickTimesMs[Math.Clamp((int)Math.Ceiling(tickSampleCount * 0.99) - 1, 0, tickSampleCount - 1)]
                : 0.0;

            ReplicationQualityMetrics q = serverMgr.QualityMetrics;
            double avgSpawnLat = q.SpawnAckCount > 0 ? (double)q.TotalSpawnLatencyTicks / q.SpawnAckCount : 0.0;
            double avgDestroyLat = q.DestroyAckCount > 0 ? (double)q.TotalDestroyLatencyTicks / q.DestroyAckCount : 0.0;
            double mispredPct = measuredTicks > 0 ? (totalMispredictions * 100.0) / (measuredTicks * botCount) : 0.0;

            Console.WriteLine("| Metric | Value |");
            Console.WriteLine("| --- | --- |");
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"| Duration / Ticks | {sw.Elapsed.TotalSeconds:F2}s / {measuredTicks:N0} ticks (60 Hz sim, 30 Hz snap) |"));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"| Tick Time (Server + 16 Bots) | mean {meanMs:F2} ms | p99 {p99Ms:F2} ms |"));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"| Combat Activity | {shotsFired:N0} shots | {lagCompHits:N0} lag-comp hits | {eliminations:N0} elims | {respawns:N0} respawns |"));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"| Authoritative Invariants | {invalidStates} invalid states | {leakedEntities} leaked entities | {totalRejectedAead} rejected AEAD |"));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"| Prediction Telemetry | {totalMispredictions:N0} mispredictions ({mispredPct:F2}%) | max correction {maxCorrectionMeters:F4} m |"));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"| Spawn Ack Latency | {q.SpawnAckCount:N0} acks | avg {avgSpawnLat:F1} ticks | max {q.MaxSpawnLatencyTicks} ticks |"));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"| Destroy Ack Latency | {q.DestroyAckCount:N0} acks | avg {avgDestroyLat:F1} ticks | max {q.MaxDestroyLatencyTicks} ticks |"));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"| Starvation / Eviction Fallbacks | {q.StarvedObjectEvents} starved | {q.BaselineEvictionFallbackCount} eviction fallbacks |"));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"| Steady-State Allocs | {allocPerTick} B/tick |"));
        }
        finally
        {
            for (int i = 0; i < botCount; i++)
            {
                clients[i]?.Dispose();
            }

            serverPool.Dispose();
        }
    }

    private static void RunFrequencyMatrix()
    {
        Console.WriteLine("## Part A: Decoupled Simulation vs Snapshot Frequency Matrix (64 players x 5,000 entities)");
        Console.WriteLine();

        FrequencyTier[] tiers =
        [
            new("30 Hz sim / 30 Hz snap", 30, 30, 1000.0 / 30.0),
            new("60 Hz sim / 30 Hz snap", 60, 30, 1000.0 / 60.0),
            new("60 Hz sim / 60 Hz snap", 60, 60, 1000.0 / 60.0),
            new("120 Hz sim / 60 Hz snap", 120, 60, 1000.0 / 120.0),
            new("120 Hz sim / 120 Hz snap", 120, 120, 1000.0 / 120.0),
        ];

        var rows = new FrequencyRow[tiers.Length];
        for (int i = 0; i < tiers.Length; i++)
        {
            rows[i] = BenchmarkFrequencyTier(tiers[i]);
        }

        Console.WriteLine("| Config | Tick Budget | Mean Tick | p99 Tick | % Budget (p99) | BW / Client | Steady Alloc | Convergence |");
        Console.WriteLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | --- |");
        foreach (FrequencyRow r in rows)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"| {r.Label} | {r.TickBudgetMs:F2} ms | {r.MeanTickMs:F2} ms | {r.P99TickMs:F2} ms | {r.BudgetPct:F1}% | {r.KbpsPerClient:F1} kbps | {r.SteadyAllocBytesPerTick} B/tick | PASS ({r.VerifiedEntities} ents) |"));
        }
    }

    private static FrequencyRow BenchmarkFrequencyTier(FrequencyTier tier)
    {
        const int conns = 64;
        const int entityCount = 5_000;
        const int activeMovers = 256;
        const float halfExtent = 250f;
        const float viewRadius = 90f;
        const int maxTracked = 256;
        int snapEvery = tier.SimHz / tier.SnapHz;
        int measureTicks = tier.SimHz; // 1 simulated second
        int warmupTicks = Math.Max(16, tier.SimHz / 2);

        var registry = new NetComponentRegistry();
        registry.Register<NetTransform3D>(new NetTransform3DSerializer());

        using var serverWorld = new EntityWorld(maxEntities: entityCount + 64);
        using var client1World = new EntityWorld(maxEntities: entityCount + 64);
        using var jobs = new JobScheduler();

        var grid = new SpatialInterestGrid(maxObjects: entityCount, cellSize: 32f);
        var filter = new SpatialInterestFilter(grid, maxConnections: conns, frameCountBeforeCulling: 4, maxTrackedPerConnection: maxTracked);
        var priority = new NetPriorityAccumulator(maxConnections: conns, maxTrackedPerConnection: maxTracked, objectCountLimiter: 48);

        var serverMgr = new ReplicationManager(
            ReplicationRole.Server,
            registry,
            maxNetEntities: entityCount,
            maxLocalEntities: entityCount + 64,
            maxConnections: conns,
            maxPacketsPerTick: 1,
            baselineRingDepth: 4,
            maxInScopePerConnection: maxTracked)
        {
            JobScheduler = jobs,
            InterestFilter = filter,
            PriorityAccumulator = priority,
        };

        var client1Mgr = new ReplicationManager(
            ReplicationRole.Client,
            registry,
            maxNetEntities: entityCount,
            maxLocalEntities: entityCount + 64,
            maxConnections: 1,
            maxPacketsPerTick: 1,
            baselineRingDepth: 4,
            maxInScopePerConnection: maxTracked);

        using var transport = new HybridLoopbackTransport(conns);
        var tfTable = serverWorld.Table<NetTransform3D>();
        var entities = new EntityId[entityCount];
        var netIds = new NetEntityId[entityCount];
        var rng = new Random(1337 + tier.SimHz * 10 + tier.SnapHz);

        for (int i = 0; i < entityCount; i++)
        {
            Entity e = serverWorld.Spawn();
            entities[i] = e.Id;
            float x = (float)((rng.NextDouble() * 2.0 - 1.0) * halfExtent);
            float z = (float)((rng.NextDouble() * 2.0 - 1.0) * halfExtent);
            tfTable.Set(e.Id, new NetTransform3D(new Vector3(x, 0f, z), Quaternion.Identity));
            NetEntityId nid = serverMgr.Replicate(e.Id);
            netIds[i] = nid;
            grid.UpdatePosition(nid.Index, x, z);
        }

        int bitBudgetPerSnap = Math.Max(1024, (64_000 / tier.SnapHz));
        for (int c = 1; c <= conns; c++)
        {
            var cid = new NetConnectionId((uint)c);
            transport.EnqueueServerConnect(cid);
            serverMgr.ProcessTransportEvents(transport, serverWorld);
            float vx = c == 1 ? 0f : (float)((rng.NextDouble() * 2.0 - 1.0) * halfExtent * 0.8);
            float vz = c == 1 ? 0f : (float)((rng.NextDouble() * 2.0 - 1.0) * halfExtent * 0.8);
            serverMgr.SetConnectionView(cid, new NetConnectionView(cid, vx, vz, viewRadius));
            serverMgr.SetConnectionBitBudget(cid, bitBudgetPerSnap);
        }

        transport.Client1Transport.EnqueueConnect();
        client1Mgr.ProcessTransportEvents(transport.Client1Transport, client1World);

        uint tick = 1;
        for (int w = 0; w < warmupTicks; w++, tick++)
        {
            MoveEntities(tfTable, grid, entities, netIds, activeMovers, halfExtent, tick);
            if ((w % snapEvery) == 0)
            {
                serverMgr.ProcessTransportEvents(transport, serverWorld);
                serverMgr.FlushTick(serverWorld, transport, new NetTick(tick));
                client1Mgr.ProcessTransportEvents(transport.Client1Transport, client1World);
                client1Mgr.FlushTick(client1World, transport.Client1Transport, new NetTick(tick));
            }
        }

        var tickTimesMs = new double[measureTicks];
        long bytesBefore = serverMgr.TotalBytesSent;
        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);

        for (int m = 0; m < measureTicks; m++, tick++)
        {
            long start = Stopwatch.GetTimestamp();
            MoveEntities(tfTable, grid, entities, netIds, activeMovers, halfExtent, tick);
            if ((m % snapEvery) == 0)
            {
                serverMgr.ProcessTransportEvents(transport, serverWorld);
                serverMgr.FlushTick(serverWorld, transport, new NetTick(tick));
            }
            tickTimesMs[m] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

            if ((m % snapEvery) == 0)
            {
                client1Mgr.ProcessTransportEvents(transport.Client1Transport, client1World);
                client1Mgr.FlushTick(client1World, transport.Client1Transport, new NetTick(tick));
            }
        }

        long allocDelta = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;
        long bytesSent = serverMgr.TotalBytesSent - bytesBefore;

        // Authoritative convergence assertion: freeze world and settle packets to client 1.
        for (int s = 0; s < 64; s++, tick++)
        {
            serverMgr.ProcessTransportEvents(transport, serverWorld);
            serverMgr.FlushTick(serverWorld, transport, new NetTick(tick));
            client1Mgr.ProcessTransportEvents(transport.Client1Transport, client1World);
            client1Mgr.FlushTick(client1World, transport.Client1Transport, new NetTick(tick));
        }

        int verified = VerifyClientConvergence(serverWorld, client1World, client1Mgr, entities, netIds);
        if (verified == 0)
        {
            throw new InvalidOperationException($"Frequency tier '{tier.Label}' failed: client 1 converged 0 entities.");
        }

        Array.Sort(tickTimesMs);
        double meanMs = 0;
        for (int i = 0; i < measureTicks; i++)
        {
            meanMs += tickTimesMs[i];
        }
        meanMs /= measureTicks;
        double p99Ms = tickTimesMs[Math.Clamp((int)Math.Ceiling(measureTicks * 0.99) - 1, 0, measureTicks - 1)];
        double budgetPct = (p99Ms / tier.TickBudgetMs) * 100.0;
        double kbpsPerClient = ((double)bytesSent / conns) * 8.0 / 1000.0;

        return new FrequencyRow(
            tier.Label,
            tier.TickBudgetMs,
            meanMs,
            p99Ms,
            budgetPct,
            kbpsPerClient,
            allocDelta / measureTicks,
            verified);
    }

    private static void RunUdpLoopbackComparison()
    {
        Console.WriteLine("## Part B: Real UdpNetTransport Loopback (Plaintext vs ChaCha20Poly1305 AEAD, 8 Clients, 256 Entities)");
        Console.WriteLine();

        UdpRow plain = BenchmarkUdpMode(useAead: false);
        UdpRow aead = BenchmarkUdpMode(useAead: true);

        Console.WriteLine("| Mode | Clients | Packets/s | Mean ms/tick | p99 ms/tick | Wire Overhead | Steady Alloc | WorkingSet / GC Heap | Rejected | Convergence |");
        Console.WriteLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | --- | ---: | --- |");
        PrintUdpRow(plain);
        PrintUdpRow(aead);
    }

    private static void PrintUdpRow(UdpRow r)
    {
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"| {r.Mode} | {r.Clients} | {r.PacketsPerSec:N0} | {r.MeanTickMs:F2} ms | {r.P99TickMs:F2} ms | +{r.WireOverheadBytes} B/pkt | {r.SteadyAllocBytesPerTick} B/tick | {r.WorkingSetMb:F1} MB / {r.GcHeapMb:F1} MB | {r.RejectedPackets} | PASS ({r.VerifiedEntities} ents) |"));
    }

    private static UdpRow BenchmarkUdpMode(bool useAead)
    {
        const int clientCount = 8;
        const int entityCount = 256;
        const int activeMovers = 64;
        const int warmupTicks = 15;
        const int measureTicks = 60;
        const float halfExtent = 60f;

        byte[]? psk = useAead ? CreateDeterministicKey() : null;
        var registry = new NetComponentRegistry();
        registry.Register<NetTransform3D>(new NetTransform3DSerializer());

        using var serverWorld = new EntityWorld(maxEntities: entityCount + 32);
        using var jobs = new JobScheduler();
        var serverMgr = new ReplicationManager(
            ReplicationRole.Server,
            registry,
            maxNetEntities: entityCount,
            maxLocalEntities: entityCount + 32,
            maxConnections: clientCount,
            maxPacketsPerTick: 2,
            baselineRingDepth: 4,
            maxInScopePerConnection: entityCount)
        {
            JobScheduler = jobs,
        };

        var serverPool = new PacketBufferPool(capacity: 2048);
        using var serverTransport = UdpNetTransport.CreateServer(
            IPAddress.Loopback,
            port: 0,
            new UdpNetTransportOptions
            {
                MaxConnections = clientCount,
                ConnectToken = 0xA1B0_8001u,
                EncryptionKey = psk,
                AllowInsecureForLocalTesting = !useAead,
                BufferPool = serverPool,
                TimeoutSeconds = 30.0,
                HeartbeatIntervalSeconds = 2.0,
            });

        int serverPort = serverTransport.LocalPort;
        var clientWorlds = new EntityWorld[clientCount];
        var clientMgrs = new ReplicationManager[clientCount];
        var clientTransports = new UdpNetTransport[clientCount];
        var clientPools = new PacketBufferPool[clientCount];

        try
        {
            for (int i = 0; i < clientCount; i++)
            {
                clientWorlds[i] = new EntityWorld(maxEntities: entityCount + 32);
                clientMgrs[i] = new ReplicationManager(
                    ReplicationRole.Client,
                    registry,
                    maxNetEntities: entityCount,
                    maxLocalEntities: entityCount + 32,
                    maxConnections: 1,
                    maxPacketsPerTick: 2,
                    baselineRingDepth: 4,
                    maxInScopePerConnection: entityCount);
                clientPools[i] = new PacketBufferPool(capacity: 512);
                clientTransports[i] = UdpNetTransport.CreateClient(
                    IPAddress.Loopback,
                    serverPort,
                    new UdpNetTransportOptions
                    {
                        ConnectToken = 0xA1B0_8001u,
                        EncryptionKey = psk,
                        AllowInsecureForLocalTesting = !useAead,
                        BufferPool = clientPools[i],
                        TimeoutSeconds = 30.0,
                        HeartbeatIntervalSeconds = 2.0,
                    });
            }

            // Complete real UDP handshakes.
            var deadline = Stopwatch.StartNew();
            while (deadline.ElapsedMilliseconds < 5000)
            {
                serverMgr.ProcessTransportEvents(serverTransport, serverWorld);
                bool allConnected = serverTransport.ActivePeerCount == clientCount;
                for (int i = 0; i < clientCount; i++)
                {
                    clientMgrs[i].ProcessTransportEvents(clientTransports[i], clientWorlds[i]);
                    if (!clientTransports[i].IsConnected)
                    {
                        allConnected = false;
                    }
                }
                if (allConnected)
                {
                    break;
                }
                Thread.Sleep(1);
            }

            if (serverTransport.ActivePeerCount != clientCount)
            {
                throw new InvalidOperationException($"UDP handshake failed: {serverTransport.ActivePeerCount}/{clientCount} connected.");
            }

            var tfTable = serverWorld.Table<NetTransform3D>();
            var entities = new EntityId[entityCount];
            var netIds = new NetEntityId[entityCount];
            var rng = new Random(2025);

            for (int i = 0; i < entityCount; i++)
            {
                Entity e = serverWorld.Spawn();
                entities[i] = e.Id;
                float x = (float)((rng.NextDouble() * 2.0 - 1.0) * halfExtent);
                float z = (float)((rng.NextDouble() * 2.0 - 1.0) * halfExtent);
                tfTable.Set(e.Id, new NetTransform3D(new Vector3(x, 0f, z), Quaternion.Identity));
                netIds[i] = serverMgr.Replicate(e.Id);
            }

            uint tick = 1;
            for (int w = 0; w < warmupTicks; w++, tick++)
            {
                MoveEntitiesNoGrid(tfTable, entities, activeMovers, halfExtent, tick);
                StepUdpTick(serverTransport, serverMgr, serverWorld, clientTransports, clientMgrs, clientWorlds, new NetTick(tick));
            }

            var tickTimesMs = new double[measureTicks];
            long packetsBefore = serverMgr.PacketsSent;
            for (int i = 0; i < clientCount; i++)
            {
                packetsBefore += clientMgrs[i].PacketsReceived;
            }

            long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
            long wallStart = Stopwatch.GetTimestamp();

            for (int m = 0; m < measureTicks; m++, tick++)
            {
                MoveEntitiesNoGrid(tfTable, entities, activeMovers, halfExtent, tick);
                long t0 = Stopwatch.GetTimestamp();
                StepUdpTick(serverTransport, serverMgr, serverWorld, clientTransports, clientMgrs, clientWorlds, new NetTick(tick));
                tickTimesMs[m] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            }

            double wallSec = Math.Max(0.0001, Stopwatch.GetElapsedTime(wallStart).TotalSeconds);
            long allocDelta = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;

            long packetsAfter = serverMgr.PacketsSent;
            for (int i = 0; i < clientCount; i++)
            {
                packetsAfter += clientMgrs[i].PacketsReceived;
            }

            // Settle over real UDP and assert exact convergence across ALL 8 clients.
            for (int s = 0; s < 24; s++, tick++)
            {
                StepUdpTick(serverTransport, serverMgr, serverWorld, clientTransports, clientMgrs, clientWorlds, new NetTick(tick));
                Thread.Sleep(1);
            }

            long rejected = serverTransport.RejectedPacketCount;
            int totalVerified = 0;
            for (int i = 0; i < clientCount; i++)
            {
                rejected += clientTransports[i].RejectedPacketCount;
                int v = VerifyClientConvergence(serverWorld, clientWorlds[i], clientMgrs[i], entities, netIds);
                if (v != entityCount)
                {
                    throw new InvalidOperationException(
                        $"UDP {(useAead ? "AEAD" : "Plaintext")} client {i} converged {v}/{entityCount} entities.");
                }
                totalVerified += v;
            }

            if (rejected != 0)
            {
                throw new InvalidOperationException($"UDP {(useAead ? "AEAD" : "Plaintext")} rejected {rejected} valid packets.");
            }

            Array.Sort(tickTimesMs);
            double meanMs = 0;
            for (int i = 0; i < measureTicks; i++)
            {
                meanMs += tickTimesMs[i];
            }
            meanMs /= measureTicks;
            double p99Ms = tickTimesMs[Math.Clamp((int)Math.Ceiling(measureTicks * 0.99) - 1, 0, measureTicks - 1)];

            using Process proc = Process.GetCurrentProcess();
            double workingSetMb = proc.WorkingSet64 / (1024.0 * 1024.0);
            double gcHeapMb = GC.GetTotalMemory(forceFullCollection: false) / (1024.0 * 1024.0);

            return new UdpRow(
                useAead ? "ChaCha20Poly1305 AEAD" : "Plaintext UDP",
                clientCount,
                (packetsAfter - packetsBefore) / wallSec,
                meanMs,
                p99Ms,
                useAead ? 34 : 10, // 18B AEAD header + 16B Poly1305 tag vs 10B plaintext header
                allocDelta / measureTicks,
                workingSetMb,
                gcHeapMb,
                rejected,
                totalVerified);
        }
        finally
        {
            for (int i = 0; i < clientCount; i++)
            {
                clientTransports[i]?.Dispose();
                clientPools[i]?.Dispose();
                clientWorlds[i]?.Dispose();
            }

            serverPool.Dispose();
        }
    }

    private static void StepUdpTick(
        UdpNetTransport serverTransport,
        ReplicationManager serverMgr,
        EntityWorld serverWorld,
        UdpNetTransport[] clientTransports,
        ReplicationManager[] clientMgrs,
        EntityWorld[] clientWorlds,
        NetTick tick)
    {
        serverMgr.ProcessTransportEvents(serverTransport, serverWorld);
        serverMgr.FlushTick(serverWorld, serverTransport, tick);

        for (int i = 0; i < clientTransports.Length; i++)
        {
            clientMgrs[i].ProcessTransportEvents(clientTransports[i], clientWorlds[i]);
            clientMgrs[i].FlushTick(clientWorlds[i], clientTransports[i], tick);
        }
    }

    private static void WaitForAllHandshakes(
        UdpNetTransport serverTransport,
        ReplicationManager serverMgr,
        EntityWorld serverWorld,
        ArenaBotClient[] clients)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 5000)
        {
            serverMgr.ProcessTransportEvents(serverTransport, serverWorld);
            bool allConnected = serverTransport.ActivePeerCount == clients.Length;
            for (int i = 0; i < clients.Length; i++)
            {
                clients[i].Manager.ProcessTransportEvents(clients[i].Transport, clients[i].World);
                if (!clients[i].Transport.IsConnected)
                {
                    allConnected = false;
                }
            }

            if (allConnected)
            {
                return;
            }

            Thread.Sleep(1);
        }

        throw new InvalidOperationException(
            $"Arena handshake timeout: {serverTransport.ActivePeerCount}/{clients.Length} connected.");
    }

    private static void SpawnArenaBot(
        int botIdx,
        EntityWorld serverWorld,
        ComponentTable<NetTransform3D> serverTf,
        ReplicationManager serverMgr,
        EntityId[] botEntityIds,
        NetEntityId[] botNetIds,
        ArenaState[] botStates,
        int[] botHealth,
        bool[] botAlive,
        float arenaHalf)
    {
        float angle = (float)(botIdx * (Math.PI * 2.0 / botEntityIds.Length));
        float r = arenaHalf * 0.55f;
        var pos = new Vector3(MathF.Cos(angle) * r, 0f, MathF.Sin(angle) * r);
        Entity e = serverWorld.Spawn();
        botEntityIds[botIdx] = e.Id;
        serverTf.Set(e.Id, new NetTransform3D(pos, Quaternion.Identity));
        botNetIds[botIdx] = serverMgr.Replicate(e.Id);
        botStates[botIdx] = new ArenaState(pos, Vector3.Zero);
        botHealth[botIdx] = 3;
        botAlive[botIdx] = true;
    }

    private static void StepArenaTick(
        uint tickVal,
        float dt,
        int snapEveryTicks,
        float arenaHalf,
        ArenaSimulation sim,
        EntityWorld serverWorld,
        ComponentTable<NetTransform3D> serverTf,
        ReplicationManager serverMgr,
        UdpNetTransport serverTransport,
        LagCompensator lagComp,
        ArenaBotClient[] clients,
        EntityId[] botEntityIds,
        NetEntityId[] botNetIds,
        ArenaState[] botStates,
        int[] botHealth,
        int[] botRespawnTicks,
        bool[] botAlive,
        ref long shotsFired,
        ref long lagCompHits,
        ref long eliminations,
        ref long respawns,
        ref long invalidStates)
    {
        var tick = new NetTick(tickVal);
        lagComp.BeginTick(tick);

        // 1. Respawn timers, deterministic bot input + client-side prediction + authoritative server sim.
        for (int i = 0; i < clients.Length; i++)
        {
            if (!botAlive[i])
            {
                if (--botRespawnTicks[i] <= 0)
                {
                    SpawnArenaBot(
                        i,
                        serverWorld,
                        serverTf,
                        serverMgr,
                        botEntityIds,
                        botNetIds,
                        botStates,
                        botHealth,
                        botAlive,
                        arenaHalf);
                    clients[i].Prediction.Initialize(tick, in botStates[i]);
                    respawns++;
                }
                continue;
            }

            ArenaInput input = BuildBotInput(i, tickVal);
            clients[i].Prediction.PredictTick(tick, in input);

            sim.Step(in botStates[i], in input, dt, out ArenaState nextState);
            sim.QuantizeState(in nextState, out ArenaState quantized);
            botStates[i] = quantized;

            if (!float.IsFinite(quantized.Position.X) ||
                !float.IsFinite(quantized.Position.Z) ||
                MathF.Abs(quantized.Position.X) > arenaHalf + 0.01f ||
                MathF.Abs(quantized.Position.Z) > arenaHalf + 0.01f)
            {
                invalidStates++;
            }

            serverTf.Set(botEntityIds[i], new NetTransform3D(quantized.Position, Quaternion.Identity));
            lagComp.TryRecordHitbox(tick, new HitboxSnapshot(botNetIds[i], quantized.Position, 1.0f));
        }

        // 2. Automated shooting with LagCompensator rewound raycasts.
        if ((tickVal % 4u) == 0u && tickVal > 4u)
        {
            int shooter = (int)((tickVal / 4u) % (uint)clients.Length);
            if (botAlive[shooter])
            {
                int target = (shooter + 1) % clients.Length;
                if (botAlive[target])
                {
                    Vector3 origin = botStates[shooter].Position;
                    Vector3 toTarget = botStates[target].Position - origin;
                    float dist = toTarget.Length();
                    if (dist > 0.1f)
                    {
                        Vector3 dir = toTarget / dist;
                        shotsFired++;
                        var rewindTick = new NetTick(tickVal - 2u);
                        if (lagComp.RaycastRewound(rewindTick, tick, origin, dir, arenaHalf * 2.5f, out LagCompHit hit, botNetIds[shooter]))
                        {
                            lagCompHits++;
                            for (int k = 0; k < clients.Length; k++)
                            {
                                if (botAlive[k] && botNetIds[k] == hit.NetId)
                                {
                                    botHealth[k]--;
                                    if (botHealth[k] <= 0)
                                    {
                                        botAlive[k] = false;
                                        botRespawnTicks[k] = 15;
                                        serverMgr.StopReplicating(botEntityIds[k]);
                                        serverWorld.Despawn(botEntityIds[k]);
                                        eliminations++;
                                    }
                                    break;
                                }
                            }
                        }
                    }
                }
            }
        }

        // 3. Replicate snapshots over real UDP+AEAD and update client reconciliation + interpolation.
        bool sendSnap = (tickVal % (uint)snapEveryTicks) == 0u;
        PumpUdpNetwork(serverTransport, serverMgr, serverWorld, clients, tick, sendSnap);

        for (int i = 0; i < clients.Length; i++)
        {
            var clientTf = clients[i].World.Table<NetTransform3D>();

            // Reconcile each bot's PredictionController strictly from its replicated client-world transform (never server memory).
            long receivedNow = clients[i].Manager.PacketsReceived;
            if (receivedNow > clients[i].LastPacketsReceived)
            {
                clients[i].LastPacketsReceived = receivedNow;
                if (botAlive[i] &&
                    clients[i].Manager.EntityMap.TryGetEntity(botNetIds[i], out EntityId selfEnt) &&
                    clients[i].World.IsAlive(selfEnt) &&
                    clientTf.Has(selfEnt))
                {
                    NetTick authTick = sendSnap ? tick : new NetTick(tickVal - 1u);
                    NetTransform3D selfPose = clientTf.GetRef(selfEnt);
                    var authState = new ArenaState(selfPose.Position, Vector3.Zero);
                    clients[i].Prediction.Reconcile(authTick, in authState);
                }
            }

            if (sendSnap)
            {
                // Feed remote replicated entities into each bot's InterpolationController and sample.
                for (int r = 0; r < clients.Length; r++)
                {
                    if (r == i || !botAlive[r])
                    {
                        continue;
                    }

                    if (clients[i].Manager.EntityMap.TryGetEntity(botNetIds[r], out EntityId localEnt) &&
                        clients[i].World.IsAlive(localEnt) &&
                        clientTf.Has(localEnt))
                    {
                        NetTransform3D pose = clientTf.GetRef(localEnt);
                        clients[i].Interpolation.RecordSnapshot(botNetIds[r], tick, pose.Position, pose.Rotation);
                        if (clients[i].Interpolation.TrySample(botNetIds[r], tickVal, out Vector3 sampledPos, out _))
                        {
                            if (!float.IsFinite(sampledPos.X) || !float.IsFinite(sampledPos.Z))
                            {
                                invalidStates++;
                            }
                        }
                    }
                }
            }
        }
    }

    private static void PumpUdpNetwork(
        UdpNetTransport serverTransport,
        ReplicationManager serverMgr,
        EntityWorld serverWorld,
        ArenaBotClient[] clients,
        NetTick tick,
        bool sendSnapshots)
    {
        serverMgr.ProcessTransportEvents(serverTransport, serverWorld);
        if (sendSnapshots)
        {
            serverMgr.FlushTick(serverWorld, serverTransport, tick);
        }

        for (int i = 0; i < clients.Length; i++)
        {
            clients[i].Manager.ProcessTransportEvents(clients[i].Transport, clients[i].World);
            if (sendSnapshots)
            {
                clients[i].Manager.FlushTick(clients[i].World, clients[i].Transport, tick);
            }
        }
    }

    private static ArenaInput BuildBotInput(int botIdx, uint tick)
    {
        float phase = (tick * 0.05f) + (botIdx * 0.7f);
        return new ArenaInput(MathF.Cos(phase), MathF.Sin(phase));
    }

    private static int VerifyClientConvergence(
        EntityWorld serverWorld,
        EntityWorld clientWorld,
        ReplicationManager clientMgr,
        EntityId[] serverEntities,
        NetEntityId[] netIds)
    {
        var serverTf = serverWorld.Table<NetTransform3D>();
        var clientTf = clientWorld.Table<NetTransform3D>();
        int verified = 0;

        for (int i = 0; i < netIds.Length; i++)
        {
            if (!clientMgr.EntityMap.TryGetEntity(netIds[i], out EntityId localEnt))
            {
                continue;
            }

            if (!clientWorld.IsAlive(localEnt) || !clientTf.Has(localEnt))
            {
                throw new InvalidOperationException($"Client entity {localEnt} mapped for {netIds[i]} is missing NetTransform3D.");
            }

            NetTransform3D expected = serverTf.GetRef(serverEntities[i]);
            NetTransform3D actual = clientTf.GetRef(localEnt);
            float posErr = Vector3.Distance(expected.Position, actual.Position);
            if (posErr > 0.02f)
            {
                throw new InvalidOperationException(
                    $"Convergence mismatch on {netIds[i]}: expected {expected.Position}, got {actual.Position} (err={posErr:F4}m).");
            }

            verified++;
        }

        return verified;
    }

    private static void MoveEntities(
        ComponentTable<NetTransform3D> tfTable,
        SpatialInterestGrid grid,
        EntityId[] entities,
        NetEntityId[] netIds,
        int activeCount,
        float halfExtent,
        uint tick)
    {
        float step = ((tick & 1u) == 0u) ? 0.35f : -0.25f;
        int limit = Math.Min(activeCount, entities.Length);
        for (int i = 0; i < limit; i++)
        {
            ref NetTransform3D tf = ref tfTable.GetRef(entities[i]);
            float nx = Math.Clamp(tf.Position.X + step, -halfExtent, halfExtent);
            float nz = Math.Clamp(tf.Position.Z + (step * 0.5f), -halfExtent, halfExtent);
            tf = new NetTransform3D(new Vector3(nx, 0f, nz), Quaternion.Identity);
            grid.UpdatePosition(netIds[i].Index, nx, nz);
        }
    }

    private static void MoveEntitiesNoGrid(
        ComponentTable<NetTransform3D> tfTable,
        EntityId[] entities,
        int activeCount,
        float halfExtent,
        uint tick)
    {
        float step = ((tick & 1u) == 0u) ? 0.35f : -0.25f;
        int limit = Math.Min(activeCount, entities.Length);
        for (int i = 0; i < limit; i++)
        {
            ref NetTransform3D tf = ref tfTable.GetRef(entities[i]);
            float nx = Math.Clamp(tf.Position.X + step, -halfExtent, halfExtent);
            float nz = Math.Clamp(tf.Position.Z + (step * 0.5f), -halfExtent, halfExtent);
            tf = new NetTransform3D(new Vector3(nx, 0f, nz), Quaternion.Identity);
        }
    }

    private static byte[] CreateDeterministicKey()
    {
        var key = new byte[32];
        for (int i = 0; i < key.Length; i++)
        {
            key[i] = (byte)(0x5Au ^ (i * 17));
        }
        return key;
    }

    private static bool IsDebugBuild()
    {
#if DEBUG
        return true;
#else
        return false;
#endif
    }

    private static class UnsafeCounters
    {
        public static long DiscardShots;
        public static long DiscardHits;
        public static long DiscardElims;
        public static long DiscardRespawns;
        public static long DiscardInvalid;
    }

    private readonly struct ArenaInput(float moveX, float moveZ)
    {
        public readonly float MoveX = moveX;
        public readonly float MoveZ = moveZ;
    }

    private readonly struct ArenaState(Vector3 position, Vector3 velocity)
    {
        public readonly Vector3 Position = position;
        public readonly Vector3 Velocity = velocity;
    }

    private sealed class ArenaSimulation(float halfExtent) : IPredictedSimulation<ArenaInput, ArenaState>
    {
        public void Step(in ArenaState state, in ArenaInput input, float fixedDeltaTime, out ArenaState nextState)
        {
            var vel = new Vector3(input.MoveX * 6f, 0f, input.MoveZ * 6f);
            Vector3 pos = state.Position + (vel * fixedDeltaTime);
            pos.X = Math.Clamp(pos.X, -halfExtent, halfExtent);
            pos.Z = Math.Clamp(pos.Z, -halfExtent, halfExtent);
            nextState = new ArenaState(pos, vel);
        }

        public void QuantizeState(in ArenaState state, out ArenaState quantized)
        {
            static float Q(float v) => MathF.Round(v * 100f) / 100f;
            quantized = new ArenaState(
                new Vector3(Q(state.Position.X), Q(state.Position.Y), Q(state.Position.Z)),
                new Vector3(Q(state.Velocity.X), Q(state.Velocity.Y), Q(state.Velocity.Z)));
        }

        public bool AreStatesWithinTolerance(
            in ArenaState predicted,
            in ArenaState authoritative,
            out Vector3 positionError,
            out Quaternion rotationError)
        {
            positionError = predicted.Position - authoritative.Position;
            rotationError = Quaternion.Identity;
            return positionError.LengthSquared() < 0.0001f;
        }
    }

    private sealed class ArenaBotClient : IDisposable
    {
        public readonly EntityWorld World;
        public readonly ReplicationManager Manager;
        public readonly PacketBufferPool Pool;
        public readonly UdpNetTransport Transport;
        public readonly PredictionController<ArenaInput, ArenaState> Prediction;
        public readonly InterpolationController Interpolation;
        public long LastPacketsReceived;

        public ArenaBotClient(
            int index,
            int serverPort,
            byte[] psk,
            NetComponentRegistry registry,
            ArenaSimulation sim,
            float dt,
            int maxEntities)
        {
            _ = index;
            World = new EntityWorld(maxEntities: maxEntities);
            Manager = new ReplicationManager(
                ReplicationRole.Client,
                registry,
                maxNetEntities: maxEntities,
                maxLocalEntities: maxEntities,
                maxConnections: 1,
                maxPacketsPerTick: 2,
                baselineRingDepth: 4,
                maxInScopePerConnection: maxEntities);
            Pool = new PacketBufferPool(capacity: 512);
            Transport = UdpNetTransport.CreateClient(
                IPAddress.Loopback,
                serverPort,
                new UdpNetTransportOptions
                {
                    ConnectToken = 0xA1B0_9001u,
                    EncryptionKey = psk,
                    BufferPool = Pool,
                    TimeoutSeconds = 30.0,
                    HeartbeatIntervalSeconds = 2.0,
                });
            Prediction = new PredictionController<ArenaInput, ArenaState>(sim, dt, capacity: 128);
            Interpolation = new InterpolationController(maxEntities: maxEntities, ringCapacity: 16, interpolationDelayTicks: 2.0);
        }

        public void Dispose()
        {
            Transport.Dispose();
            Pool.Dispose();
            World.Dispose();
        }
    }

    /// <summary>
    /// Zero-allocation transport bridging Connection 1 to a real client <see cref="ReplicationManager"/> while auto-acking connections 2..N.
    /// </summary>
    private sealed class HybridLoopbackTransport : INetTransport
    {
        private readonly PacketBufferPool _pool;
        private readonly Queue<NetTransportEvent> _serverEvents;
        private ushort _autoAckSeq;

        public ClientSideTransport Client1Transport { get; }

        public HybridLoopbackTransport(int maxConnections)
        {
            int cap = Math.Max(256, maxConnections * 4);
            _pool = new PacketBufferPool(capacity: cap, bufferSize: 1400);
            _serverEvents = new Queue<NetTransportEvent>(cap);
            Client1Transport = new ClientSideTransport(this, _pool);
        }

        public bool IsServer => true;
        public PacketBufferPool BufferPool => _pool;

        public void EnqueueServerConnect(NetConnectionId id)
        {
            _serverEvents.Enqueue(new NetTransportEvent(NetTransportEventKind.Connected, id, NetChannelKind.Control, default));
        }

        internal void EnqueueServerData(NetConnectionId id, NetChannelKind channel, ReadOnlySpan<byte> payload)
        {
            if (!_pool.TryRent(out PacketBuffer pkt))
            {
                return;
            }

            payload.CopyTo(pkt.BufferSpan);
            _serverEvents.Enqueue(new NetTransportEvent(NetTransportEventKind.Data, id, channel, pkt.WithLength(payload.Length)));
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
            if (connectionId.Value == 1)
            {
                Client1Transport.EnqueueData(channel, payload);
                return true;
            }

            var reader = new NetBitReader(payload);
            if (!NetPacketHeader.TryRead(ref reader, out NetPacketHeader hdr))
            {
                return true;
            }

            if (!_pool.TryRent(out PacketBuffer ackPkt))
            {
                return true;
            }

            var writer = new NetBitWriter(ackPkt.BufferSpan);
            var ackHdr = new NetPacketHeader(
                hdr.ProtocolHash,
                ++_autoAckSeq,
                hdr.Sequence,
                0xFFFF_FFFFu,
                hdr.Tick,
                flags: 2);
            ackHdr.Write(ref writer);
            _serverEvents.Enqueue(new NetTransportEvent(NetTransportEventKind.Data, connectionId, NetChannelKind.Control, ackPkt.WithLength(writer.Flush())));
            return true;
        }

        public void Disconnect(NetConnectionId connectionId)
        {
            _serverEvents.Enqueue(new NetTransportEvent(NetTransportEventKind.Disconnected, connectionId, NetChannelKind.Control, default));
        }

        public void Dispose()
        {
            while (_serverEvents.Count > 0)
            {
                _serverEvents.Dequeue().Packet.Release();
            }

            Client1Transport.Dispose();
            _pool.Dispose();
        }
    }

    private sealed class ClientSideTransport(HybridLoopbackTransport server, PacketBufferPool pool) : INetTransport
    {
        private readonly Queue<NetTransportEvent> _events = new(128);

        public bool IsServer => false;
        public PacketBufferPool BufferPool => pool;

        public void EnqueueConnect()
        {
            _events.Enqueue(new NetTransportEvent(NetTransportEventKind.Connected, new NetConnectionId(1), NetChannelKind.Control, default));
        }

        public void EnqueueData(NetChannelKind channel, ReadOnlySpan<byte> payload)
        {
            if (!pool.TryRent(out PacketBuffer pkt))
            {
                return;
            }

            payload.CopyTo(pkt.BufferSpan);
            _events.Enqueue(new NetTransportEvent(NetTransportEventKind.Data, new NetConnectionId(1), channel, pkt.WithLength(payload.Length)));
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
            server.EnqueueServerData(new NetConnectionId(1), channel, payload);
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
        }
    }
}
