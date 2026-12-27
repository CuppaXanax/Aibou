using System.Numerics;
using System.Runtime.Versioning;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Importers;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.World;
using Aibou.World.Components;

[assembly: SupportedOSPlatform("windows10.0")]

namespace Aibou.Benchmarks;

public static class GpuStressRunner
{
    public static async Task RunAllAsync()
    {
        Console.WriteLine("=== Aibou Direct3D 12 Hardware Stress Suite (1280x720) ===");
        Console.WriteLine($"{"Scenario",-38} | {"Draws",5} | {"CPU avg",8} | {"CPU p99",8} | {"GPU ms",7} | {"FPS",7} | {"Alloc/f",7}");
        Console.WriteLine(new string('-', 98));

        await RunSyntheticPbrStressAsync("PBR x10  @ 720p", 10, 1280, 720);
        await RunSyntheticPbrStressAsync("PBR x150 @ 720p", 150, 1280, 720);
        await RunSyntheticPbrStressAsync("PBR x250 @ 720p", 250, 1280, 720);
        await RunSyntheticPbrStressAsync("PBR x150 @ 1080p", 150, 1920, 1080);
        await RunSyntheticPbrStressAsync("PBR x150 @ 4K (2160p)", 150, 3840, 2160);

        string seedSanPath = Core.BenchmarkAssetResolver.TryFindRepoAsset("Seed-san.vrm") ?? string.Empty;
        if (File.Exists(seedSanPath))
        {
            await RunVrmCrowdStressAsync("Seed-san x1  @ 720p  (21 prims)", seedSanPath, 1, 1280, 720);
            await RunVrmCrowdStressAsync("Seed-san x1  @ 1080p (21 prims)", seedSanPath, 1, 1920, 1080);
            await RunVrmCrowdStressAsync("Seed-san x1  @ 4K    (21 prims)", seedSanPath, 1, 3840, 2160);
            await RunVrmCrowdStressAsync("Seed-san x5  @ 1080p (105 prims)", seedSanPath, 5, 1920, 1080);
            await RunVrmCrowdStressAsync("Seed-san x10 @ 1080p (210 prims)", seedSanPath, 10, 1920, 1080);
            await RunVrmCrowdStressAsync("Seed-san x10 @ 4K    (210 prims)", seedSanPath, 10, 3840, 2160);
        }
    }

    private static async Task RunSyntheticPbrStressAsync(string label, int instanceCount, uint width, uint height)
    {
        var profiler = new FrameProfiler(256);
        using var host = AibouHostBuilder.Create()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
            })
            .AddContentSystem()
            .AddContentProvider(_ => new InMemoryPbrProvider())
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
            })
            .AddWorld()
            .AddWorldRendering()
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRHIDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<IContentManager>();
        var world = host.Services.GetRequiredService<EntityWorld>();

        var modelHandle = await content.LoadModelAsync("mem://pbr.glb");
        int grid = (int)MathF.Ceiling(MathF.Sqrt(instanceCount));
        for (int i = 0; i < instanceCount; i++)
        {
            int gx = i % grid;
            int gz = i / grid;
            var e = world.Spawn();
            e.Position = new Vector3((gx - grid * 0.5f) * 2.0f, 0f, -gz * 2.0f - 2.0f);
            e.Set(RenderModelData.Create(modelHandle));
        }

        var cam = world.Spawn("Cam");
        cam.Position = new Vector3(0, 6f, 8f);
        cam.Set(CameraData.CreatePrimary(new Vector3(0, 0, -6f)));

        host.RunFrames(20);
        profiler.Reset();
        host.RunFrames(90);
        rhi.WaitIdle();

        PrintRow(label, renderer.DrawCallsLastFrame, profiler.ComputeSummary(0), rhi.LastGpuFrameTimeMs);
    }

    private static async Task RunVrmCrowdStressAsync(string label, string vrmPath, int avatarCount, uint width, uint height)
    {
        var profiler = new FrameProfiler(256);
        using var host = AibouHostBuilder.Create()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
            })
            .AddContentSystem(o => { o.ContentRoot = Path.GetDirectoryName(vrmPath)!; })
            .AddAnimationSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
            })
            .AddWorld()
            .AddWorldRendering()
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRHIDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<IContentManager>();
        var world = host.Services.GetRequiredService<EntityWorld>();

        var handle = await content.LoadModelAsync(vrmPath);
        for (int i = 0; i < avatarCount; i++)
        {
            var e = world.Spawn();
            e.Position = new Vector3((i - (avatarCount - 1) * 0.5f) * 1.4f, 0f, -(i / 5) * 1.8f);
            e.Set(RenderModelData.Create(handle, lodBias: 0.25f));
        }

        var cam = world.Spawn("Cam");
        cam.Position = new Vector3(0, 1.3f, 5.0f);
        cam.Set(CameraData.CreatePrimary(new Vector3(0, 0.9f, 0)));

        host.RunFrames(15);
        profiler.Reset();
        host.RunFrames(60);
        rhi.WaitIdle();

        PrintRow(label, renderer.DrawCallsLastFrame, profiler.ComputeSummary(0), rhi.LastGpuFrameTimeMs);
    }

    private static void PrintRow(string label, int draws, ProfilerSummary s, double gpuMs)
    {
        double frameMs = System.Math.Max(s.AvgFrameMs, gpuMs);
        double fps = frameMs > 0.0001 ? 1000.0 / frameMs : 0;
        Console.WriteLine($"{label,-38} | {draws,5} | {s.AvgFrameMs,5:F2} ms | {s.P99FrameMs,5:F2} ms | {gpuMs,4:F2} ms | {fps,7:F0} | {s.SteadyStateMaxFrameAllocatedBytes,5} B");
    }

    private sealed class InMemoryPbrProvider : IContentProvider
    {
        public string Name => "InMemoryPbr";
        public bool CanHandle(string uri) => uri.StartsWith("mem://", StringComparison.OrdinalIgnoreCase);
        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default) =>
            Task.FromResult<Stream>(new MemoryStream(SampleAssetGenerator.GeneratePbrGltf2Glb(), writable: false));
    }
}
