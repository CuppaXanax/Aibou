using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Aibou.Abstractions;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Hosting;
using Aibou.Core.Jobs;
using Aibou.Core.Math;
using Aibou.Core.Memory;
using Aibou.Rendering;
using Aibou.Rendering.Sprites;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.World;
using Aibou.World.Components;

namespace Aibou.Benchmarks;

/// <summary>Opt-in actual-engine Epic 12 profiles; timings are reports only and never fail a run.</summary>
internal static class Epic12PerformanceRunner
{
    private const uint Width = 320;
    private const uint Height = 180;
    private const int SpriteCount = 512;
    private const int StaticInstanceCount = 128;
    private const int AvatarCount = 5;
    private const int WorkerCount = 4;
    private const int WorkerDispatchItems = 16_384;
    private static readonly long[] s_workerRangeCounts = new long[WorkerCount + 1];
    private static readonly JobRangeDelegate s_workerDispatch = CountWorkerRange;

    private static readonly string[] ProfileNames = ["sprites", "static3d", "vrm", "physics", "networking", "game", "workers"];

    public static async Task RunAsync(string[] args)
    {
        int samples = ReadPositiveOption(args, "--samples", 30);
        int warmup = ReadPositiveOption(args, "--warmup", 10);
        int networkSeconds = ReadPositiveOption(args, "--network-seconds", 5);
        int disposalIterations = ReadPositiveOption(args, "--disposal-iterations", 10);
        string? reportPath = ReadPathOption(args, "--report");
        string[] selected = ReadProfiles(args);
        AppContext.SetSwitch("Aibou.HotReload.IsSupported", true);

        using Process process = Process.GetCurrentProcess();
        var telemetry = new RunTelemetry(samples, warmup, process);
        Console.WriteLine("=== Epic 12 actual-engine performance profiles ===");
        Console.WriteLine($"Runtime .NET {Environment.Version}; OS {Environment.OSVersion}; " +
                          $"{Environment.ProcessorCount} logical processors; samples {samples}, warmup {warmup}; " +
                          $"timing is observational only.");
        Console.WriteLine("RHI: D3D12. Set AIBOU_PERF_WARP=1 to select the software adapter.");

        foreach (string profile in selected)
        {
            switch (profile)
            {
                case "sprites":
                    telemetry.RunProfile(process, "sprites.2d-system+batch+rhi", () => RunSpriteProfile(telemetry));
                    break;
                case "static3d":
                    telemetry.RunProfile(process, "static3d.pbr-glb+world-rendering", () => RunModelProfile(telemetry, vrm: false));
                    break;
                case "vrm":
                    telemetry.RunProfile(process, "vrm.import+animation+skinned-render", () => RunModelProfile(telemetry, vrm: true));
                    break;
                case "physics":
                    telemetry.RunProfile(process, "physics.jolt-four-scenarios", PhysicsBenchmarkRunner.Run);
                    break;
                case "networking":
                    telemetry.RunProfile(process, "networking.udp-aead-16-client-arena",
                        () => NetcodeProductionBenchmarkRunner.RunArenaSoak(networkSeconds));
                    break;
                case "game":
                    telemetry.RunProfile(process, "game.mixed-10k-movement+5-vrm+128-static-pbr",
                        () => RunRepresentativeGame(telemetry));
                    break;
                case "workers":
                    telemetry.RunProfile(process, "workers.host+parallel-range+arena-repeated-disposal",
                        () => telemetry.RunWorkerDisposalSoak(process, disposalIterations));
                    break;
            }
        }

        ResourceSample beforeFullCollection = Capture(process);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        ResourceSample afterFullCollection = Capture(process);
        telemetry.SetFinalSamples(beforeFullCollection, afterFullCollection);
        telemetry.Print();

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
                OperatingSystem = Environment.OSVersion.ToString(),
                ProcessorCount = Environment.ProcessorCount,
                AdapterPreference = Environment.GetEnvironmentVariable("AIBOU_PERF_WARP") == "1" ? "D3D12-WARP" : "D3D12-default",
                Samples = samples,
                Warmup = warmup,
                DisposalIterations = disposalIterations,
                Profiles = telemetry.Profiles,
                Stages = telemetry.Stages,
                WorkerDisposalCycles = telemetry.WorkerDisposalCycles,
                FinalResourceSamples = telemetry.FinalSamples
            }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine($"JSON report: {fullPath}");
        }
    }

    private static void RunSpriteProfile(RunTelemetry telemetry)
    {
        var provider = new MemoryContentProvider();
        const string textureUri = "benchmark://sprite-atlas.png";
        byte[] imageBytes = CreatePng();
        provider.Add(textureUri, imageBytes);

        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(ConfigureRhi)
            .AddContentSystem()
            .AddContentProvider(_ => provider)
            .AddRenderGraph(o =>
            {
                o.Width = Width;
                o.Height = Height;
                o.ClearColor = Color4.Black;
            })
            .AddSpriteBatch(SpriteCount)
            .AddWorld2D(maxEntities: SpriteCount + 4)
            .AddWorldRendering()
            .Build();
        host.Start();

        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var world = host.Services.GetRequiredService<EntityWorld>();
        var batch = host.Services.GetRequiredService<SpriteBatch>();

        AssetHandle<AibouTexture> texture = default;
        telemetry.MeasureStage("sprites.content-cold-texture-load", 1, 0,
            () => texture = content.LoadTextureAsync(textureUri).GetAwaiter().GetResult());
        telemetry.MeasureStage("sprites.content-warm-cache-hit", telemetry.Samples, telemetry.Warmup,
            () =>
            {
                AssetHandle<AibouTexture> warm = content.LoadTextureAsync(textureUri).GetAwaiter().GetResult();
                if (warm != texture)
                {
                    throw new InvalidOperationException("Warm texture load did not return the cached handle.");
                }
            });
        telemetry.MeasureStage("sprites.content-reload", telemetry.Samples, 0, () =>
        {
            if (!content.ReloadFromBytesAsync(textureUri, imageBytes).GetAwaiter().GetResult() ||
                content.CommitReloads() <= 0)
            {
                throw new InvalidOperationException("Sprite texture reload did not commit.");
            }
        });

        SpriteTexture spriteTexture = renderer.GetOrUploadTexture(texture);
        var camera = world.Spawn("PerfSpriteCamera", Transform2D.Identity);
        camera.Set(Camera2D.CreatePrimary(pixelsPerUnit: 8f));
        for (int i = 0; i < SpriteCount; i++)
        {
            var entity = world.Spawn($"PerfSprite-{i}",
                new Transform2D(new Vector2((i % 32) * 10f, (i / 32) * 10f)));
            entity.Set(SpriteRenderer2D.Create(spriteTexture, new Vector2(8f, 8f)));
        }

        host.RunFrames(telemetry.Warmup);
        telemetry.MeasureStage("sprites.frame.512-rendered", telemetry.Samples, 0, () =>
        {
            host.Tick(1.0 / 60.0);
            if (batch.SpritesDrawnLastFrame != SpriteCount)
            {
                throw new InvalidOperationException($"Sprite path drew {batch.SpritesDrawnLastFrame} of {SpriteCount} sprites.");
            }
        });
    }

    private static void RunModelProfile(RunTelemetry telemetry, bool vrm)
    {
        string uri = vrm ? "benchmark://avatar.vrm" : "benchmark://static.glb";
        byte[] assetBytes = vrm
            ? SampleAssetGenerator.GenerateVrm1HumanoidAvatar()
            : SampleAssetGenerator.GeneratePbrGltf2Glb();
        var provider = new MemoryContentProvider();
        provider.Add(uri, assetBytes);

        var builder = AibouHostBuilder.Create()
            .UseD3D12Rhi(ConfigureRhi)
            .AddContentSystem()
            .AddContentProvider(_ => provider);
        if (vrm)
        {
            builder.AddAnimationSystem();
        }

        using IAibouHost host = builder
            .AddStandard3DRenderer(o =>
            {
                o.Width = Width;
                o.Height = Height;
                o.EnableTemporalJitter = false;
            })
            .AddWorld(maxEntities: vrm ? 1024 : StaticInstanceCount + 8)
            .AddWorldRendering()
            .Build();
        host.Start();

        var content = host.Services.GetRequiredService<ContentManager>();
        var world = host.Services.GetRequiredService<EntityWorld>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        AssetHandle<AibouModel> modelHandle = default;
        telemetry.MeasureStage($"{(vrm ? "vrm" : "static3d")}.content-cold-import", 1, 0,
            () => modelHandle = content.LoadModelAsync(uri).GetAwaiter().GetResult());
        if (!content.TryGetModel(modelHandle, out AibouModel? imported) || imported is null || imported.Meshes.Length == 0)
        {
            throw new InvalidOperationException($"The {(vrm ? "VRM" : "static GLB")} importer returned no mesh.");
        }

        telemetry.MeasureStage($"{(vrm ? "vrm" : "static3d")}.content-warm-cache-hit", telemetry.Samples, telemetry.Warmup,
            () =>
            {
                AssetHandle<AibouModel> warm = content.LoadModelAsync(uri).GetAwaiter().GetResult();
                if (warm != modelHandle)
                {
                    throw new InvalidOperationException("Warm model load did not return the cached handle.");
                }
            });
        telemetry.MeasureStage($"{(vrm ? "vrm" : "static3d")}.content-reload-commit", telemetry.Samples, 0, () =>
        {
            if (!content.ReloadFromBytesAsync(uri, assetBytes).GetAwaiter().GetResult() ||
                content.CommitReloads() <= 0)
            {
                throw new InvalidOperationException("Model reload did not commit.");
            }
        });

        Entity camera = world.Spawn("PerfCamera");
        camera.Set(CameraData.CreatePrimary(new Vector3(0, 0, 10)));
        Entity sun = world.Spawn("PerfSun");
        sun.Set(DirectionalLightData.CreateDefault());
        int instanceCount = vrm ? AvatarCount : StaticInstanceCount;
        for (int i = 0; i < instanceCount; i++)
        {
            Entity instance = world.Spawn(vrm ? $"PerfAvatar-{i}" : $"PerfStatic-{i}");
            instance.Position = vrm
                ? new Vector3((i - (AvatarCount - 1) / 2f) * 1.6f, 0, 0)
                : new Vector3((i % 16) * 1.5f - 11.25f, (i / 16) * 1.5f - 5.25f, 0);
            if (vrm && !world.BindModelAnimation(instance, modelHandle))
            {
                throw new InvalidOperationException("Synthetic VRM did not bind its skeleton to the animation system.");
            }

            instance.Set(RenderModelData.Create(modelHandle, lodBias: 0));
        }

        host.RunFrames(telemetry.Warmup);
        telemetry.MeasureStage(vrm ? "vrm.frame.5-animated-avatars" : "static3d.frame.128-pbr-instances",
            telemetry.Samples, 0, () => host.Tick(1.0 / 60.0));
        _ = renderer.DrawCallsLastFrame;
    }

    private static void RunRepresentativeGame(RunTelemetry telemetry)
    {
        const string vrmUri = "benchmark://game-avatar.vrm";
        const string modelUri = "benchmark://game-prop.glb";
        byte[] vrmBytes = SampleAssetGenerator.GenerateVrm1HumanoidAvatar();
        byte[] modelBytes = SampleAssetGenerator.GeneratePbrGltf2Glb();
        var provider = new MemoryContentProvider();
        provider.Add(vrmUri, vrmBytes);
        provider.Add(modelUri, modelBytes);

        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(ConfigureRhi)
            .AddContentSystem()
            .AddContentProvider(_ => provider)
            .AddAnimationSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = Width;
                o.Height = Height;
                o.EnableTemporalJitter = false;
            })
            .AddWorld(maxEntities: 16_384)
            .AddWorldRendering()
            .Build();
        host.Start();

        var content = host.Services.GetRequiredService<ContentManager>();
        var world = host.Services.GetRequiredService<EntityWorld>();
        AssetHandle<AibouModel> avatarHandle = default;
        AssetHandle<AibouModel> propHandle = default;

        MeasureModelCacheLifecycle(telemetry, content, "game.avatar", vrmUri, vrmBytes,
            handle => avatarHandle = handle);
        MeasureModelCacheLifecycle(telemetry, content, "game.prop", modelUri, modelBytes,
            handle => propHandle = handle);
        for (int i = 0; i < AvatarCount; i++)
        {
            Entity avatar = world.Spawn($"GameAvatar-{i}");
            avatar.Position = new Vector3((i - (AvatarCount - 1) / 2f) * 1.6f, 0, 0);
            if (!world.BindModelAnimation(avatar, avatarHandle))
            {
                throw new InvalidOperationException("Representative game profile could not bind the synthetic avatar skeleton.");
            }

            avatar.Set(RenderModelData.Create(avatarHandle, lodBias: 0));
        }

        for (int i = 0; i < 128; i++)
        {
            Entity prop = world.Spawn($"GameProp-{i}");
            prop.Position = new Vector3((i % 16) * 1.5f - 11.25f, (i / 16) * 1.5f - 5.25f, -2f);
            prop.Set(RenderModelData.Create(propHandle, lodBias: 0));
        }

        var movement = world.Table<GameVelocity>();
        for (int i = 0; i < 10_000; i++)
        {
            Entity entity = world.Spawn($"GameAgent-{i}");
            entity.Position = new Vector3(i % 128, 0, (i / 128) % 128);
            movement.Set(entity.Id, new GameVelocity { Linear = new Vector3(0.5f, 0, -0.25f) });
        }
        world.AddSystem(new GameMovementSystem());

        Entity camera = world.Spawn("GameCamera");
        camera.Set(CameraData.CreatePrimary(new Vector3(0, 0, 24)));
        Entity sun = world.Spawn("GameSun");
        sun.Set(DirectionalLightData.CreateDefault());

        host.RunFrames(telemetry.Warmup);
        telemetry.MeasureStage("game.frame.10k-moving+5-vrm+128-static", telemetry.Samples, 0,
            () => host.Tick(1.0 / 60.0));
    }

    private static void MeasureModelCacheLifecycle(
        RunTelemetry telemetry,
        ContentManager content,
        string prefix,
        string uri,
        byte[] bytes,
        Action<AssetHandle<AibouModel>> captureHandle)
    {
        AssetHandle<AibouModel> handle = default;
        telemetry.MeasureStage($"{prefix}.content-cold-import", 1, 0,
            () =>
            {
                handle = content.LoadModelAsync(uri).GetAwaiter().GetResult();
                captureHandle(handle);
            });
        telemetry.MeasureStage($"{prefix}.content-warm-cache-hit", telemetry.Samples, telemetry.Warmup, () =>
        {
            if (content.LoadModelAsync(uri).GetAwaiter().GetResult() != handle)
            {
                throw new InvalidOperationException($"Warm load did not return the cached {prefix} handle.");
            }
        });
        telemetry.MeasureStage($"{prefix}.content-reload-commit", telemetry.Samples, 0, () =>
        {
            if (!content.ReloadFromBytesAsync(uri, bytes).GetAwaiter().GetResult() ||
                content.CommitReloads() <= 0)
            {
                throw new InvalidOperationException($"Reload did not commit for {prefix}.");
            }
        });
    }

    private struct GameVelocity
    {
        public Vector3 Linear;
    }

    private sealed class GameMovementSystem : IWorldSystem
    {
        public TickPhase Phase => TickPhase.PrePhysics;

        public void Execute(EntityWorld world, float deltaTime)
        {
            var velocities = world.Table<GameVelocity>();
            var values = velocities.Values;
            var entities = velocities.Entities;
            var positions = world.Transforms.Positions;
            for (int i = 0; i < values.Length; i++)
            {
                positions[entities[i].SlotIndex] += values[i].Linear * deltaTime;
            }
        }
    }

    private static void ConfigureRhi(D3D12RhiOptions options)
    {
        options.InitialWidth = Width;
        options.InitialHeight = Height;
        if (Environment.GetEnvironmentVariable("AIBOU_PERF_WARP") == "1")
        {
            options.AdapterPreference = RhiAdapterPreference.Software;
        }
    }

    private static void CountWorkerRange(int start, int end, int workerIndex)
    {
        Interlocked.Increment(ref s_workerRangeCounts[workerIndex]);
        Thread.SpinWait(40);
    }

    private static byte[] CreatePng()
    {
        const int width = 8;
        const int height = 8;
        byte[] scanlines = new byte[height * (1 + width * 4)];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int offset = y * (1 + width * 4) + 1 + x * 4;
                scanlines[offset] = (byte)(x < 4 ? 240 : 20);
                scanlines[offset + 1] = (byte)(y < 4 ? 80 : 200);
                scanlines[offset + 2] = 120;
                scanlines[offset + 3] = 255;
            }
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(scanlines);
        }

        using var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 8;
        header[9] = 6;
        WritePngChunk(png, "IHDR", header);
        WritePngChunk(png, "IDAT", compressed.ToArray());
        WritePngChunk(png, "IEND", ReadOnlySpan<byte>.Empty);
        return png.ToArray();
    }

    private static void WritePngChunk(Stream output, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);
        byte[] typeBytes = Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);

        uint crc = uint.MaxValue;
        foreach (byte value in typeBytes)
        {
            crc = UpdateCrc(crc, value);
        }

        foreach (byte value in data)
        {
            crc = UpdateCrc(crc, value);
        }

        Span<byte> checksum = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(checksum, ~crc);
        output.Write(checksum);
    }

    private static uint UpdateCrc(uint crc, byte value)
    {
        crc ^= value;
        for (int bit = 0; bit < 8; bit++)
        {
            crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }

        return crc;
    }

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

    private static string[] ReadProfiles(string[] args)
    {
        int index = Array.IndexOf(args, "--only");
        if (index < 0)
        {
            return ProfileNames;
        }

        if (index + 1 >= args.Length)
        {
            throw new ArgumentException("--only requires a comma-separated profile list.");
        }

        string[] selected = args[index + 1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(static profile => profile.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (selected.Length == 0 || selected.Any(profile => !ProfileNames.Contains(profile, StringComparer.Ordinal)))
        {
            throw new ArgumentException($"--only must list one or more of: {string.Join(", ", ProfileNames)}.");
        }

        return selected;
    }

    private sealed class MemoryContentProvider : IContentProvider
    {
        private readonly Dictionary<string, byte[]> _assets = new(StringComparer.OrdinalIgnoreCase);
        public string Name => "Epic12BenchmarkMemory";
        public void Add(string uri, byte[] data) => _assets.Add(uri, data);
        public bool CanHandle(string uri) => _assets.ContainsKey(uri);
        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<Stream>(new MemoryStream(_assets[uri], writable: false));
        }
    }

    private sealed class RunTelemetry(int samples, int warmup, Process process)
    {
        public int Samples { get; } = samples;
        public int Warmup { get; } = warmup;
        public List<ProfileMeasurement> Profiles { get; } = [];
        public List<StageMeasurement> Stages { get; } = [];
        public List<WorkerDisposalMeasurement> WorkerDisposalCycles { get; } = [];
        public List<ResourceSample> FinalSamples { get; } = [];

        public void RunProfile(Process process, string name, Action workload)
        {
            ResourceSample before = Capture(process);
            long threadBefore = GC.GetAllocatedBytesForCurrentThread();
            long processBefore = GC.GetTotalAllocatedBytes(precise: true);
            long start = Stopwatch.GetTimestamp();
            workload();
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            long threadBytes = GC.GetAllocatedBytesForCurrentThread() - threadBefore;
            long processBytes = GC.GetTotalAllocatedBytes(precise: true) - processBefore;
            ResourceSample after = Capture(process);
            Profiles.Add(new ProfileMeasurement(name, elapsed, threadBytes, processBytes, before, after));
        }

        public void MeasureStage(string name, int sampleCount, int warmupCount, Action operation)
        {
            for (int i = 0; i < warmupCount; i++)
            {
                operation();
            }

            ResourceSample before = Capture(process);
            var elapsed = new double[sampleCount];
            long threadBytes = 0;
            long processBytes = 0;
            for (int i = 0; i < sampleCount; i++)
            {
                long threadStart = GC.GetAllocatedBytesForCurrentThread();
                long processStart = GC.GetTotalAllocatedBytes(precise: true);
                long start = Stopwatch.GetTimestamp();
                operation();
                elapsed[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                threadBytes += GC.GetAllocatedBytesForCurrentThread() - threadStart;
                processBytes += GC.GetTotalAllocatedBytes(precise: true) - processStart;
            }
            Array.Sort(elapsed);
            ResourceSample after = Capture(process);
            Stages.Add(new StageMeasurement(
                name,
                sampleCount,
                Percentile(elapsed, 0.50),
                Percentile(elapsed, 0.95),
                Percentile(elapsed, 0.99),
                elapsed[^1],
                (double)threadBytes / sampleCount,
                (double)processBytes / sampleCount,
                before,
                after));
        }

        public void RunWorkerDisposalSoak(Process process, int iterations)
        {
            RunWorkerDisposalCycle(process, iteration: 0, record: false);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            for (int iteration = 1; iteration <= iterations; iteration++)
            {
                RunWorkerDisposalCycle(process, iteration, record: true);
            }
        }

        private void RunWorkerDisposalCycle(Process process, int iteration, bool record)
        {
            ResourceSample before = Capture(process);
            long processStart = GC.GetTotalAllocatedBytes(precise: true);
            var stopwatch = Stopwatch.StartNew();
            var tracker = new MemoryBudgetTracker();
            long firstMainThreadBytes;
            long firstWorkerThreadBytes;
            long steadyMainThreadBytes;
            long steadyWorkerThreadBytes;
            long ranges;

            using (IAibouHost host = AibouHostBuilder.Create()
                       .ConfigureFrameArena(64 * 1024)
                       .AddJobScheduler(WorkerCount)
                       .AddWorld(maxEntities: 64)
                       .Build())
            {
                host.Start();
                host.RunFrames(1);
                JobScheduler scheduler = host.Services.GetRequiredService<JobScheduler>();

                Array.Clear(s_workerRangeCounts);
                using (var nativeProbe = new LinearArena(64 * 1024, tracker: tracker))
                {
                    nativeProbe.Allocate<byte>(4096);
                    scheduler.DispatchParallelFor(
                        WorkerDispatchItems,
                        batchSize: 16,
                        s_workerDispatch,
                        adaptiveInlineThreshold: 0);

                    firstMainThreadBytes = scheduler.LastDispatchMainThreadAllocatedBytes;
                    firstWorkerThreadBytes = scheduler.LastDispatchWorkerAllocatedBytes;
                    Array.Clear(s_workerRangeCounts);
                    scheduler.DispatchParallelFor(
                        WorkerDispatchItems,
                        batchSize: 16,
                        s_workerDispatch,
                        adaptiveInlineThreshold: 0);
                    steadyMainThreadBytes = scheduler.LastDispatchMainThreadAllocatedBytes;
                    steadyWorkerThreadBytes = scheduler.LastDispatchWorkerAllocatedBytes;
                    ranges = 0;
                    for (int i = 0; i < s_workerRangeCounts.Length; i++)
                    {
                        ranges += Interlocked.Read(ref s_workerRangeCounts[i]);
                    }
                }

                if (tracker.GetStats(MemoryDomain.UnmanagedArena).CurrentBytes != 0)
                {
                    throw new InvalidOperationException("The native arena remained tracked after disposal.");
                }
            }

            stopwatch.Stop();
            long processBytes = GC.GetTotalAllocatedBytes(precise: true) - processStart;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            ResourceSample after = Capture(process);

            long expectedRanges = (WorkerDispatchItems + 15) / 16;
            if (ranges != expectedRanges)
            {
                throw new InvalidOperationException($"Worker dispatch completed {ranges} of {expectedRanges} ranges.");
            }

            if (record)
            {
                MemoryDomainStats arenaStats = tracker.GetStats(MemoryDomain.UnmanagedArena);
                if (arenaStats.PeakBytes != 64 * 1024)
                {
                    throw new InvalidOperationException($"Expected an exact 65,536-byte native arena peak, got {arenaStats.PeakBytes} bytes.");
                }

                WorkerDisposalCycles.Add(new WorkerDisposalMeasurement(
                    iteration,
                    stopwatch.Elapsed.TotalMilliseconds,
                    firstMainThreadBytes,
                    firstWorkerThreadBytes,
                    steadyMainThreadBytes,
                    steadyWorkerThreadBytes,
                    processBytes,
                    ranges,
                    64 * 1024,
                    arenaStats.PeakBytes,
                    arenaStats.CurrentBytes,
                    before,
                    after));
            }
        }

        public void SetFinalSamples(ResourceSample before, ResourceSample after)
        {
            FinalSamples.Add(before);
            FinalSamples.Add(after);
        }

        public void Print()
        {
            Console.WriteLine();
            Console.WriteLine("| Profile | Elapsed ms | Calling-thread B | Process-wide B | Private Δ B | Working-set Δ B | Handles Δ | Threads Δ |");
            Console.WriteLine("|---|---:|---:|---:|---:|---:|---:|---:|");
            foreach (ProfileMeasurement profile in Profiles)
            {
                Console.WriteLine($"| {profile.Name} | {profile.ElapsedMilliseconds.ToString("F3", CultureInfo.InvariantCulture)} | " +
                    $"{profile.CallingThreadAllocatedBytes:N0} | {profile.ProcessAllocatedBytes:N0} | " +
                    $"{profile.After.PrivateBytes - profile.Before.PrivateBytes:N0} | " +
                    $"{profile.After.WorkingSetBytes - profile.Before.WorkingSetBytes:N0} | " +
                    $"{profile.After.HandleCount - profile.Before.HandleCount} | " +
                    $"{profile.After.ThreadCount - profile.Before.ThreadCount} |");
            }
            Console.WriteLine();
            Console.WriteLine("| Stage | Samples | p50 ms | p95 ms | p99 ms | max ms | Calling-thread B/op | Process-wide B/op | Private Δ B | WS Δ B |");
            Console.WriteLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
            foreach (StageMeasurement stage in Stages)
            {
                Console.WriteLine($"| {stage.Name} | {stage.Samples} | {stage.P50Milliseconds.ToString("F4", CultureInfo.InvariantCulture)} | " +
                    $"{stage.P95Milliseconds.ToString("F4", CultureInfo.InvariantCulture)} | " +
                    $"{stage.P99Milliseconds.ToString("F4", CultureInfo.InvariantCulture)} | " +
                    $"{stage.MaxMilliseconds.ToString("F4", CultureInfo.InvariantCulture)} | " +
                    $"{stage.CallingThreadAllocatedBytesPerOperation.ToString("F0", CultureInfo.InvariantCulture)} | " +
                    $"{stage.ProcessAllocatedBytesPerOperation.ToString("F0", CultureInfo.InvariantCulture)} | " +
                    $"{stage.After.PrivateBytes - stage.Before.PrivateBytes:N0} | " +
                    $"{stage.After.WorkingSetBytes - stage.Before.WorkingSetBytes:N0} |");
            }
            if (WorkerDisposalCycles.Count > 0)
            {
                Console.WriteLine();
                Console.WriteLine("| Disposal cycle | Elapsed ms | First worker B | Warm worker B | First main B | Warm main B | Process-wide B | Worker ranges | Native arena peak B | Native remaining B | Private Δ B | Handles Δ | Threads Δ |");
                Console.WriteLine("|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
                foreach (WorkerDisposalMeasurement cycle in WorkerDisposalCycles)
                {
                    Console.WriteLine($"| {cycle.Iteration} | {cycle.ElapsedMilliseconds.ToString("F3", CultureInfo.InvariantCulture)} | " +
                        $"{cycle.FirstWorkerThreadAllocatedBytes:N0} | {cycle.SteadyWorkerThreadAllocatedBytes:N0} | " +
                        $"{cycle.FirstMainThreadAllocatedBytes:N0} | {cycle.SteadyMainThreadAllocatedBytes:N0} | " +
                        $"{cycle.ProcessAllocatedBytes:N0} | {cycle.WorkerRanges:N0} | {cycle.TrackedNativeArenaPeakBytes:N0} | " +
                        $"{cycle.TrackedNativeBytesAfterDispose:N0} | " +
                        $"{cycle.After.PrivateBytes - cycle.Before.PrivateBytes:N0} | " +
                        $"{cycle.After.HandleCount - cycle.Before.HandleCount} | {cycle.After.ThreadCount - cycle.Before.ThreadCount} |");
                }
                Console.WriteLine("OS private/working-set and handle/thread deltas are process-wide proxies; the tracked arena bytes are exact engine-owned unmanaged capacity.");
            }
            if (FinalSamples.Count == 2)
            {
                ResourceSample before = FinalSamples[0];
                ResourceSample after = FinalSamples[1];
                Console.WriteLine($"Post-run full-GC samples: managed heap {before.ManagedHeapBytes:N0} -> {after.ManagedHeapBytes:N0} B; " +
                    $"GC committed {before.GcCommittedBytes:N0} -> {after.GcCommittedBytes:N0} B; " +
                    $"private bytes {before.PrivateBytes:N0} -> {after.PrivateBytes:N0} B; " +
                    $"working set {before.WorkingSetBytes:N0} -> {after.WorkingSetBytes:N0} B; " +
                    $"handles {before.HandleCount} -> {after.HandleCount}; threads {before.ThreadCount} -> {after.ThreadCount}.");
            }
            Console.WriteLine("No elapsed-time or process-growth thresholds are applied by this profile.");
        }

        private static double Percentile(double[] sorted, double percentile) =>
            sorted[Math.Clamp((int)Math.Ceiling(sorted.Length * percentile) - 1, 0, sorted.Length - 1)];
    }

    private sealed record ResourceSample(
        DateTimeOffset TimestampUtc,
        long TotalAllocatedBytes,
        long ManagedHeapBytes,
        long GcCommittedBytes,
        long WorkingSetBytes,
        long PrivateBytes,
        int HandleCount,
        int ThreadCount);

    private sealed record ProfileMeasurement(
        string Name,
        double ElapsedMilliseconds,
        long CallingThreadAllocatedBytes,
        long ProcessAllocatedBytes,
        ResourceSample Before,
        ResourceSample After);

    private sealed record StageMeasurement(
        string Name,
        int Samples,
        double P50Milliseconds,
        double P95Milliseconds,
        double P99Milliseconds,
        double MaxMilliseconds,
        double CallingThreadAllocatedBytesPerOperation,
        double ProcessAllocatedBytesPerOperation,
        ResourceSample Before,
        ResourceSample After);

    private sealed record WorkerDisposalMeasurement(
        int Iteration,
        double ElapsedMilliseconds,
        long FirstMainThreadAllocatedBytes,
        long FirstWorkerThreadAllocatedBytes,
        long SteadyMainThreadAllocatedBytes,
        long SteadyWorkerThreadAllocatedBytes,
        long ProcessAllocatedBytes,
        long WorkerRanges,
        long TrackedNativeArenaCapacityBytes,
        long TrackedNativeArenaPeakBytes,
        long TrackedNativeBytesAfterDispose,
        ResourceSample Before,
        ResourceSample After);
}
