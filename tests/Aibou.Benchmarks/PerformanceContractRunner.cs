using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.Core.Memory;
using Aibou.Levels;
using Aibou.Levels.Streaming;
using Aibou.World;

namespace Aibou.Benchmarks;

/// <summary>Portable, deterministic CPU-side contracts for latency, allocation and resource lifetimes.</summary>
internal static class PerformanceContractRunner
{
    private const int DefaultSamples = 100;
    private const int DefaultWarmup = 10;
    private const int WorldEntityCount = 10_000;

    public static void Run(string[] args)
    {
        int samples = ReadPositiveOption(args, "--samples", DefaultSamples);
        int warmup = ReadPositiveOption(args, "--warmup", DefaultWarmup);
        string? reportPath = ReadPathOption(args, "--report");
        using Process process = Process.GetCurrentProcess();
        var rows = new List<Measurement>(12);
        Console.WriteLine("=== Aibou Portable Performance Contracts (12 workloads) ===");
        Console.WriteLine($"Runtime .NET {Environment.Version}; {Environment.ProcessorCount} logical processors; " +
                          $"{warmup} warmups, {samples} samples; timings are diagnostic unless an external budget is set.");

        var vectors = Enumerable.Range(0, 4096)
            .Select(i => new Vector3(i * 0.01f, i * 0.02f, i * -0.005f))
            .ToArray();
        int sink = 0;
        rows.Add(Measure("math.scalar", warmup, samples, () =>
        {
            float value = 1;
            for (int i = 0; i < 4096; i++)
            {
                value = value * 1.00001f + i * 0.00001f;
            }

            sink ^= (int)value;
        }));
        rows.Add(Measure("math.vector-transform", warmup, samples, () =>
        {
            Vector3 sum = Vector3.Zero;
            for (int i = 0; i < vectors.Length; i++)
            {
                sum += Vector3.Transform(vectors[i], Matrix4x4.Identity);
            }

            sink ^= (int)sum.X;
        }));

        using (var arena = new LinearArena(1024 * 1024))
        {
            rows.Add(Measure("memory.linear-arena", warmup, samples, [Aibou.Core.Diagnostics.ThreadAffine] () =>
            {
                arena.Reset();
                _ = arena.Allocate<Matrix4x4>(512);
            }, allocationLimit: 0));
        }

        using (var pool = new UnmanagedPool<Matrix4x4>(1024))
        {
            rows.Add(Measure("memory.unmanaged-pool", warmup, samples, () =>
            {
                var handle = pool.Allocate(Matrix4x4.Identity);
                if (!pool.Free(handle))
                {
                    throw new InvalidOperationException("UnmanagedPool failed to free its benchmark allocation.");
                }
            }, allocationLimit: 0));
        }

        using (var world = new EntityWorld(maxEntities: 16_384))
        {
            var velocities = world.Table<Velocity>();
            for (int i = 0; i < WorldEntityCount; i++)
            {
                var entity = world.Spawn();
                velocities.Set(entity.Id, new Velocity { Linear = new Vector3(1, 0.5f, -0.25f) });
            }
            rows.Add(Measure("world.10k-entity-update", warmup, samples, () =>
            {
                var values = velocities.Values;
                var entities = velocities.Entities;
                var positions = world.Transforms.Positions;
                for (int i = 0; i < values.Length; i++)
                {
                    positions[entities[i].SlotIndex] += values[i].Linear * (1f / 60f);
                }
            }, allocationLimit: 0));
        }

        using (IAibouHost bareHost = AibouHostBuilder.Create().Build())
        {
            bareHost.Start();
            rows.Add(Measure("host.bare-tick", warmup, samples, () => bareHost.Tick(1.0 / 60.0), allocationLimit: 0));
        }

        using (IAibouHost subsystemHost = CreateHost(subsystemCount: 8))
        {
            subsystemHost.Start();
            rows.Add(Measure("host.8-subsystem-tick", warmup, samples,
                () => subsystemHost.Tick(1.0 / 60.0), allocationLimit: 0));
        }

        rows.Add(MeasurePhased("host.startup", warmup, samples,
            () => CreateHost(subsystemCount: 4),
            host => host.Start(),
            host => host.Dispose(),
            includeSetupInTiming: true));
        rows.Add(MeasurePhased("host.teardown", warmup, samples,
            () =>
            {
                IAibouHost host = CreateHost(subsystemCount: 4);
                host.Start();
                return host;
            },
            host => host.Dispose(),
            _ => { }));

        LevelStreamingManifest manifest = CreateManifest(cellCount: 128);
        rows.Add(Measure("streaming.manifest-load-unload", warmup, samples, () =>
        {
            string json = LevelStreamingManifest.SerializeJson(manifest);
            LevelStreamingManifest parsed = LevelStreamingManifest.DeserializeJson(json);
            if (parsed.Cells.Length != manifest.Cells.Length)
            {
                throw new InvalidOperationException("Streaming manifest roundtrip changed the cell count.");
            }

            RunStreamingTransition();
        }));

        using (var streamWorld = new EntityWorld(maxEntities: 256))
        using (var streamer = new LevelStreamer(streamWorld, new LevelLoader(new MemoryContentProvider(
                       "unused", [])),
                   CreateManifest(cellCount: 128)))
        {
            streamer.Update(Vector3.Zero);
            rows.Add(Measure("streaming.idle-128-cells", warmup, samples,
                () => streamer.Update(Vector3.Zero), allocationLimit: 0));
        }

        long managedBeforeSoak = GC.GetTotalMemory(forceFullCollection: true);
        ResourceSample resourcesBeforeSoak = Capture(process);
        rows.Add(Measure("resources.create-dispose-soak", warmup, samples, () =>
        {
            for (int i = 0; i < 10; i++)
            {
                using var soakWorld = new EntityWorld(maxEntities: 256);
                using var soakArena = new LinearArena(4096);
                _ = soakArena.Allocate<long>(32);
            }
        }));
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long managedAfterSoak = GC.GetTotalMemory(forceFullCollection: true);
        ResourceSample resourcesAfterSoak = Capture(process);
        long maxRetainedManagedBytes = ReadNonNegativeLong("AIBOU_PERF_MAX_RETAINED_MANAGED_BYTES", 32L * 1024 * 1024);
        long managedGrowth = Math.Max(0, managedAfterSoak - managedBeforeSoak);
        if (managedGrowth > maxRetainedManagedBytes)
        {
            throw new InvalidOperationException($"Resource soak retained {managedGrowth:N0} managed bytes; budget is {maxRetainedManagedBytes:N0} B.");
        }

        PrintRows(rows);
        Console.WriteLine($"Resource soak retained managed growth: {managedGrowth:N0} B (budget {maxRetainedManagedBytes:N0} B); " +
                          $"private bytes {resourcesBeforeSoak.PrivateBytes:N0} -> {resourcesAfterSoak.PrivateBytes:N0} B, " +
                          $"working set {resourcesBeforeSoak.WorkingSetBytes:N0} -> {resourcesAfterSoak.WorkingSetBytes:N0} B, " +
                          $"handles {resourcesBeforeSoak.HandleCount} -> {resourcesAfterSoak.HandleCount}, " +
                          $"threads {resourcesBeforeSoak.ThreadCount} -> {resourcesAfterSoak.ThreadCount} (informational).");
        if (sink == int.MinValue)
        {
            Console.WriteLine(sink);
        }

        if (reportPath is not null)
        {
            string fullPath = Path.GetFullPath(reportPath);
            string? directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(fullPath, JsonSerializer.Serialize(new
            {
                Runtime = Environment.Version.ToString(),
                ProcessorCount = Environment.ProcessorCount,
                Warmup = warmup,
                Samples = samples,
                ManagedGrowthBytes = managedGrowth,
                ResourcesBeforeSoak = resourcesBeforeSoak,
                ResourcesAfterSoak = resourcesAfterSoak,
                Workloads = rows
            }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine($"JSON report: {fullPath}");
        }
    }

    private static Measurement Measure(string name, int warmup, int samples, Action operation, long? allocationLimit = null)
    {
        for (int i = 0; i < warmup; i++)
        {
            operation();
        }

        var elapsed = new double[samples];
        long threadAllocated = 0;
        long processAllocated = 0;
        for (int i = 0; i < samples; i++)
        {
            long beforeThreadAllocation = GC.GetAllocatedBytesForCurrentThread();
            long beforeProcessAllocation = GC.GetTotalAllocatedBytes(precise: true);
            long start = Stopwatch.GetTimestamp();
            operation();
            elapsed[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            threadAllocated += GC.GetAllocatedBytesForCurrentThread() - beforeThreadAllocation;
            processAllocated += GC.GetTotalAllocatedBytes(precise: true) - beforeProcessAllocation;
        }

        Array.Sort(elapsed);
        double meanAllocated = (double)threadAllocated / samples;
        var result = new Measurement(name, samples, meanAllocated, (double)processAllocated / samples, Percentile(elapsed, 0.50),
            Percentile(elapsed, 0.95), Percentile(elapsed, 0.99), elapsed[^1], allocationLimit);
        if (allocationLimit is long limit && meanAllocated > limit)
        {
            throw new InvalidOperationException($"{name} allocated {meanAllocated.ToString("F2", CultureInfo.InvariantCulture)} B/op; budget is {limit} B/op.");
        }

        return result;
    }

    private static Measurement MeasurePhased(
        string name,
        int warmup,
        int samples,
        Func<IAibouHost> setup,
        Action<IAibouHost> timedOperation,
        Action<IAibouHost> cleanup,
        bool includeSetupInTiming = false)
    {
        for (int i = 0; i < warmup; i++)
        {
            IAibouHost warmupHost = setup();
            try
            { timedOperation(warmupHost); }
            finally { cleanup(warmupHost); }
        }

        var elapsed = new double[samples];
        long threadAllocated = 0;
        long processAllocated = 0;
        for (int i = 0; i < samples; i++)
        {
            long beforeAllocation;
            long beforeProcessAllocation;
            long start;
            IAibouHost host;
            if (includeSetupInTiming)
            {
                beforeAllocation = GC.GetAllocatedBytesForCurrentThread();
                beforeProcessAllocation = GC.GetTotalAllocatedBytes(precise: true);
                start = Stopwatch.GetTimestamp();
                host = setup();
            }
            else
            {
                host = setup();
                beforeAllocation = GC.GetAllocatedBytesForCurrentThread();
                beforeProcessAllocation = GC.GetTotalAllocatedBytes(precise: true);
                start = Stopwatch.GetTimestamp();
            }

            try
            {
                timedOperation(host);
                elapsed[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                threadAllocated += GC.GetAllocatedBytesForCurrentThread() - beforeAllocation;
                processAllocated += GC.GetTotalAllocatedBytes(precise: true) - beforeProcessAllocation;
            }
            finally
            {
                cleanup(host);
            }
        }

        Array.Sort(elapsed);
        return new Measurement(name, samples, (double)threadAllocated / samples, (double)processAllocated / samples,
            Percentile(elapsed, 0.50), Percentile(elapsed, 0.95), Percentile(elapsed, 0.99),
            elapsed[^1], null);
    }

    private static void RunStreamingTransition()
    {
        const string uri = "benchmark/transition.aiboulvl";
        byte[] bytes = LevelLoader.Serialize(new LevelDocument
        {
            Name = "benchmark-streaming-cell",
            Entities = [new LevelEntityDesc { Id = "entity", Name = "streamed" }]
        });
        var provider = new MemoryContentProvider(uri, bytes);
        var loader = new LevelLoader(provider);
        using var world = new EntityWorld(maxEntities: 32);
        using var streamer = new LevelStreamer(world, loader, new LevelStreamingManifest
        {
            CellSize = 16,
            LoadRadius = 8,
            UnloadRadius = 16,
            Cells = [new LevelCellDescriptor { Coord = new LevelCellCoord(0, 0), LevelUri = uri }]
        });

        streamer.Update(Vector3.Zero);
        streamer.FlushPendingLoadsAsync().GetAwaiter().GetResult();
        if (streamer.LoadedCellCount != 1)
        {
            throw new InvalidOperationException("Streaming load did not reach the Loaded state.");
        }

        streamer.Update(new Vector3(64, 0, 0));
        world.CommitCommands();
        if (streamer.LoadedCellCount != 0 ||
            streamer.GetCellState(new LevelCellCoord(0, 0)) != LevelCellState.Unloaded)
        {
            throw new InvalidOperationException("Streaming unload did not return the cell to the Unloaded state.");
        }
    }

    private static void PrintRows(IEnumerable<Measurement> rows)
    {
        Console.WriteLine();
        Console.WriteLine("| Workload | Calling-thread B/op | Process-wide B/op | p50 ms | p95 ms | p99 ms | max ms | Gate |");
        Console.WriteLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | --- |");
        foreach (Measurement row in rows)
        {
            string gate = row.AllocationLimit is long limit
                ? $"{row.CallingThreadAllocatedBytesPerOperation.ToString("F2", CultureInfo.InvariantCulture)} <= {limit}"
                : "reported";
            Console.WriteLine($"| {row.Name} | {row.CallingThreadAllocatedBytesPerOperation.ToString("F2", CultureInfo.InvariantCulture)} | " +
                              $"{row.ProcessAllocatedBytesPerOperation.ToString("F2", CultureInfo.InvariantCulture)} | " +
                              $"{row.P50Ms.ToString("F4", CultureInfo.InvariantCulture)} | " +
                              $"{row.P95Ms.ToString("F4", CultureInfo.InvariantCulture)} | " +
                              $"{row.P99Ms.ToString("F4", CultureInfo.InvariantCulture)} | " +
                              $"{row.MaxMs.ToString("F4", CultureInfo.InvariantCulture)} | {gate} |");
        }
    }

    private static double Percentile(double[] sorted, double percentile) =>
        sorted[Math.Clamp((int)Math.Ceiling(sorted.Length * percentile) - 1, 0, sorted.Length - 1)];

    private static IAibouHost CreateHost(int subsystemCount)
    {
        var builder = AibouHostBuilder.Create();
        for (int i = 0; i < subsystemCount; i++)
        {
            int subsystemId = i;
            builder.AddSubsystem(_ => new NoopSubsystem(subsystemId));
        }
        return builder.Build();
    }

    private static LevelStreamingManifest CreateManifest(int cellCount)
    {
        var cells = new LevelCellDescriptor[cellCount];
        for (int i = 0; i < cells.Length; i++)
        {
            cells[i] = new LevelCellDescriptor
            {
                Coord = new LevelCellCoord(i, 0),
                LevelUri = $"benchmark/cell-{i}.aiboulvl",
                WorldOffset = new Vector3(100_000 + i * 512, 0, 0)
            };
        }
        return new LevelStreamingManifest { CellSize = 256, LoadRadius = 32, UnloadRadius = 48, Cells = cells };
    }

    private static int ReadPositiveOption(string[] args, string name, int fallback)
    {
        int index = Array.IndexOf(args, name);
        if (index < 0)
        {
            return fallback;
        }

        if (index + 1 >= args.Length || !int.TryParse(args[index + 1], out int value) || value <= 0)
        {
            throw new ArgumentException($"{name} requires a positive integer.");
        }

        return value;
    }

    private static string? ReadPathOption(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        if (index < 0)
        {
            return null;
        }

        if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
        {
            throw new ArgumentException($"{name} requires a file path.");
        }

        return args[index + 1];
    }

    private static long ReadNonNegativeLong(string name, long fallback) =>
        long.TryParse(Environment.GetEnvironmentVariable(name), out long value) && value >= 0 ? value : fallback;

    private static ResourceSample Capture(Process process)
    {
        process.Refresh();
        return new ResourceSample(
            DateTimeOffset.UtcNow,
            GC.GetTotalAllocatedBytes(precise: false),
            GC.GetTotalMemory(forceFullCollection: false),
            GC.GetGCMemoryInfo().TotalCommittedBytes,
            process.WorkingSet64,
            process.PrivateMemorySize64,
            process.HandleCount,
            process.Threads.Count);
    }

    private sealed record Measurement(
        string Name,
        int Samples,
        double CallingThreadAllocatedBytesPerOperation,
        double ProcessAllocatedBytesPerOperation,
        double P50Ms,
        double P95Ms,
        double P99Ms,
        double MaxMs,
        long? AllocationLimit);

    private sealed record ResourceSample(
        DateTimeOffset TimestampUtc,
        long TotalAllocatedBytes,
        long ManagedHeapBytes,
        long GcCommittedBytes,
        long WorkingSetBytes,
        long PrivateBytes,
        int HandleCount,
        int ThreadCount);

    private struct Velocity
    {
        public Vector3 Linear;
    }

    private sealed class NoopSubsystem(int id) : IEngineSubsystem
    {
        public string Name => $"benchmark-{id}";
        public void Initialize(IAibouServiceProvider services) { }
        public void Tick(FrameContext context) { }
        public void Shutdown() { }
        public void Dispose() { }
    }

    private sealed class MemoryContentProvider(string uri, byte[] bytes) : IContentProvider
    {
        public string Name => "BenchmarkMemory";
        public bool CanHandle(string candidate) => StringComparer.Ordinal.Equals(candidate, uri);
        public Task<Stream> OpenReadAsync(string candidate, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<Stream>(new MemoryStream(bytes, writable: false));
        }
    }
}
