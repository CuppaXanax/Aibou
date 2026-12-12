using System.Numerics;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Platform;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Runtime;
using Aibou.World;
using Aibou.World.Components;

namespace Aibou.Benchmarks;

/// <summary>
/// Full-stack Anime / NPR Crowd stress benchmark exercising real animated <c>Seed-san.vrm</c> characters
/// through the complete 10/10 Anime/Trigun pipeline:
/// 4-cascade CSM + Preetham Sky/IBL + GTAO + DDGI Probe GI + DepthPrePass + HairShadowPass +
/// MainGeometryPass + OutlinePass + EdgeOutlinePass + Karis Bloom + Display-Space FXAA.
/// </summary>
public static class AnimeCrowdBenchmarkRunner
{
    public static async Task RunAsync(string? tracePath = null)
    {
        Console.WriteLine("=== Aibou Full-Stack Anime/NPR Crowd Stress Benchmark (Direct3D 12) ===");
        Console.WriteLine("Stack: 4x CSM + Sky/IBL + GTAO + ProbeGI (RsmUpdateInterval=4) + DepthPrePass + HairShadow + Outlines + EdgeLines + Bloom + FXAA");
        Console.WriteLine($"{"Scenario",-28} | {"Chars",5} | {"Prims",5} | {"CPU avg",8} | {"CPU p99",8} | {"GPU ms",7} | {"FPS",5} | {"Drop(D/S)",9} | {"Alloc/60f",10}");
        Console.WriteLine(new string('-', 108));

        await RunScenarioAsync("1x   Seed-san | 1080p", 1, 1920, 1080);
        await RunScenarioAsync("10x  Seed-san | 1080p", 10, 1920, 1080);
        await RunScenarioAsync("25x  Seed-san | 1080p", 25, 1920, 1080, tracePath);
        await RunScenarioAsync("50x  Seed-san | 1080p", 50, 1920, 1080);
        await RunScenarioAsync("100x Seed-san | 1080p", 100, 1920, 1080);
        await RunScenarioAsync("1x   Seed-san | 4K", 1, 3840, 2160);
        await RunScenarioAsync("10x  Seed-san | 4K", 10, 3840, 2160);
    }

    public static void RunWindowed(int characterCount = 10)
    {
        const uint width = 1280;
        const uint height = 720;
        string seedSanPath = @"D:\gamedev\aibou\assets\Seed-san.vrm";
        int maxInstances = System.Math.Max(8192, characterCount * 32);
        int maxDraws = System.Math.Max(16384, characterCount * 160);

        using var host = AibouHostBuilder.Create()
            .UseWindowsPlatform(o =>
            {
                o.Title = $"Aibou Anime Crowd — {characterCount}x Seed-san Full 10/10 NPR Stack | Drag Orbit, Wheel Zoom, ESC Exit";
                o.Width = width;
                o.Height = height;
                o.Resizable = false;
            })
            .UseD3D12Rhi(o => { o.InitialWidth = width; o.InitialHeight = height; })
            .AddContentSystem(o => { o.ContentRoot = Path.GetDirectoryName(seedSanPath) ?? AppContext.BaseDirectory; })
            .AddContentProvider(_ => new SyntheticVrmProvider())
            .AddAnimationSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.MaxSceneInstances = maxInstances;
                o.MaxDrawsPerFrame = maxDraws;
                o.RsmUpdateInterval = 4;
                o.EnableTemporalJitter = false;
                o.UseGlobalIllumination(true)
                 .UseStylizedNpr(screenSpaceOutlines: true)
                 .UsePostProcessing(bloom: true, fxaa: true);
            })
            .AddWorld(maxEntities: System.Math.Max(4096, characterCount * 8))
            .AddWorldRendering()
            .AddRuntime()
            .Build();

        host.Start();
        var platform = host.Services.GetRequiredService<IPlatformSubsystem>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<IContentManager>();
        var world = host.Services.GetRequiredService<EntityWorld>();

        renderer.Scene.Tonemap = TonemapMode.NprGraphic;
        renderer.Scene.BloomIntensity = 0.2f;
        renderer.Scene.ScreenSpaceOutlineStrength = 0.65f;

        var vrmHandle = File.Exists(seedSanPath)
            ? content.LoadModelAsync(seedSanPath).GetAwaiter().GetResult()
            : content.LoadModelAsync("crowd://avatar.vrm").GetAwaiter().GetResult();

        // Respect each VRM material's authored outlineWidth; never force thick hulls onto face/mouth/eye materials.
        if (content.TryGetModel(vrmHandle, out var model) && model is not null)
        {
            for (int m = 0; m < model.Materials.Length; m++)
            {
                if (content.TryGetMaterial(model.Materials[m], out var mat) && mat is not null)
                {
                    bool isFaceOrEye = mat.Name.Contains("eye", StringComparison.OrdinalIgnoreCase)
                        || mat.Name.Contains("face", StringComparison.OrdinalIgnoreCase)
                        || mat.Name.Contains("body_bake", StringComparison.OrdinalIgnoreCase);
                    if (isFaceOrEye)
                    {
                        mat.SetScalar(MaterialParameterNames.OutlineWidth, 0.0f);
                    }
                    else if (mat.GetScalar(MaterialParameterNames.OutlineWidth, 0.0f) <= 0.0001f)
                    {
                        mat.SetScalar(MaterialParameterNames.OutlineWidth, 0.0015f);
                    }
                }
            }
        }

        int cols = (int)MathF.Ceiling(MathF.Sqrt(characterCount));
        int rows = (characterCount + cols - 1) / Math.Max(cols, 1);
        for (int i = 0; i < characterCount; i++)
        {
            int row = i / cols;
            int col = i % cols;
            var avatar = world.Spawn($"Anime_{i}");
            avatar.Position = new Vector3((col - (cols - 1) * 0.5f) * 1.4f, 0f, -(row - (rows - 1) * 0.5f) * 1.6f);
            world.BindModelAnimation(avatar, vrmHandle);
            avatar.Set(RenderModelData.Create(vrmHandle));
        }

        var target = new Vector3(0f, 0.9f, 0f);
        var cam = world.Spawn("MainCam");
        cam.Set(CameraData.CreatePrimary(target));
        var sun = world.Spawn("Sun");
        sun.Set(DirectionalLightData.CreateDefault());

        float yaw = 0.0f, pitch = 0.16f, dist = 3.2f + cols * 0.9f;
        bool userInteracted = false;

        Console.WriteLine($"Live Anime Crowd window running ({characterCount}x Seed-san full 10/10 NPR stack)...");
        host.RunWithWindow(dt =>
        {
            var input = platform.Input;
            if (input.WasKeyPressed(KeyCode.Escape)) platform.Window.Dispose();
            if (input.IsMouseButtonDown(MouseButton.Left))
            {
                userInteracted = true;
                yaw -= input.MouseDelta.X * 0.008f;
                pitch = System.Math.Clamp(pitch + input.MouseDelta.Y * 0.006f, -1.2f, 1.2f);
            }
            if (MathF.Abs(input.ScrollWheelDelta) > 0.001f)
            {
                dist = System.Math.Clamp(dist - input.ScrollWheelDelta * 0.45f, 1.2f, 35.0f);
            }
            if (!userInteracted) yaw += (float)dt * 0.25f;

            cam.Position = new Vector3(
                target.X + MathF.Sin(yaw) * MathF.Cos(pitch) * dist,
                target.Y + MathF.Sin(pitch) * dist,
                target.Z + MathF.Cos(yaw) * MathF.Cos(pitch) * dist);
        });
    }

    private static async Task RunScenarioAsync(string label, int characterCount, uint width, uint height, string? tracePath = null)
    {
        string seedSanPath = @"D:\gamedev\aibou\assets\Seed-san.vrm";
        var profiler = new FrameProfiler();

        // Scale draw & scene capacities so we measure real throughput before hitting default soft caps.
        int maxInstances = System.Math.Max(8192, characterCount * 32);
        int maxDraws = System.Math.Max(8192, characterCount * 160);

        using var host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o => { o.InitialWidth = width; o.InitialHeight = height; })
            .AddContentSystem(o => { o.ContentRoot = Path.GetDirectoryName(seedSanPath) ?? AppContext.BaseDirectory; })
            .AddContentProvider(_ => new SyntheticVrmProvider())
            .AddAnimationSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.MaxSceneInstances = maxInstances;
                o.MaxDrawsPerFrame = maxDraws;
                o.RsmUpdateInterval = 4;
                o.UseGlobalIllumination(true)
                 .UseStylizedNpr(screenSpaceOutlines: true)
                 .UsePostProcessing(bloom: true, fxaa: true);
            })
            .AddWorld(maxEntities: System.Math.Max(4096, characterCount * 8))
            .AddWorldRendering()
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<IContentManager>();
        var world = host.Services.GetRequiredService<EntityWorld>();

        renderer.Scene.Tonemap = TonemapMode.NprGraphic;
        renderer.Scene.BloomIntensity = 0.2f;
        renderer.Scene.ScreenSpaceOutlineStrength = 0.65f;

        var vrmHandle = File.Exists(seedSanPath)
            ? await content.LoadModelAsync(seedSanPath)
            : await content.LoadModelAsync("crowd://avatar.vrm");

        content.TryGetModel(vrmHandle, out var model);
        int primsPerChar = model?.Meshes.Length ?? 1;

        // Respect each VRM material's authored outlineWidth; keep face/mouth/eye meshes free of thick inverted hulls.
        if (model is not null)
        {
            for (int m = 0; m < model.Materials.Length; m++)
            {
                if (content.TryGetMaterial(model.Materials[m], out var mat) && mat is not null)
                {
                    bool isFaceOrEye = mat.Name.Contains("eye", StringComparison.OrdinalIgnoreCase)
                        || mat.Name.Contains("face", StringComparison.OrdinalIgnoreCase)
                        || mat.Name.Contains("body_bake", StringComparison.OrdinalIgnoreCase);
                    if (isFaceOrEye)
                    {
                        mat.SetScalar(MaterialParameterNames.OutlineWidth, 0.0f);
                    }
                    else if (mat.GetScalar(MaterialParameterNames.OutlineWidth, 0.0f) <= 0.0001f)
                    {
                        mat.SetScalar(MaterialParameterNames.OutlineWidth, 0.0015f);
                    }
                }
            }
        }

        // Arrange crowd in a compact grid facing the camera
        int cols = (int)MathF.Ceiling(MathF.Sqrt(characterCount));
        for (int i = 0; i < characterCount; i++)
        {
            int row = i / cols;
            int col = i % cols;
            var avatar = world.Spawn($"Anime_{i}");
            avatar.Position = new Vector3((col - (cols - 1) * 0.5f) * 1.4f, 0f, -row * 1.6f);
            world.BindModelAnimation(avatar, vrmHandle);
            avatar.Set(RenderModelData.Create(vrmHandle));
        }

        float camDist = 3.2f + cols * 0.9f;
        var cam = world.Spawn("MainCam");
        cam.Position = new Vector3(0f, 1.5f + cols * 0.15f, camDist);
        cam.Set(CameraData.CreatePrimary(new Vector3(0f, 0.9f, -(characterCount / Math.Max(cols, 1)) * 0.6f)));

        var sun = world.Spawn("Sun");
        sun.Set(DirectionalLightData.CreateDefault());

        // Warmup (ensures pipelines, textures, mips, and Tiered-PGO settle)
        host.RunFrames(15, 1.0 / 60.0);
        rhi.WaitIdle();
        profiler.Reset();

        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        PerfettoTraceRecorder? trace = BenchmarkPassReport.RunFrames(host, renderer, rhi, tracePath);
        ulong uploadBytes = rhi.LastFrameUploadBytes;
        rhi.WaitIdle();
        long procAlloc = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;

        var s = profiler.ComputeSummary(0);
        double gpuMs = rhi.LastGpuFrameTimeMs;
        double frameMs = System.Math.Max(s.AvgFrameMs, gpuMs);
        double fps = frameMs > 0.0001 ? 1000.0 / frameMs : 0;
        string dropped = $"{renderer.DrawsDroppedLastFrame}/{renderer.SkinnedDrawsDroppedLastFrame}";

        Console.WriteLine(
            $"{label,-28} | {characterCount,5} | {characterCount * primsPerChar,5} | {s.AvgFrameMs,5:F2} ms | {s.P99FrameMs,5:F2} ms | {gpuMs,4:F2} ms | {fps,5:F0} | {dropped,9} | {procAlloc,8} B");
        if (characterCount == 25 || characterCount == 100)
            BenchmarkPassReport.Print(renderer, uploadBytes);
        if (trace is not null) BenchmarkPassReport.CompleteTrace(host, rhi, trace, tracePath!);
    }

    private sealed class SyntheticVrmProvider : IContentProvider
    {
        public string Name => "AnimeCrowdSynthetic";
        public bool CanHandle(string uri) => uri.StartsWith("crowd://", StringComparison.OrdinalIgnoreCase);
        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            byte[] data = SampleAssetGenerator.GenerateVrm1HumanoidAvatar();
            return Task.FromResult<Stream>(new MemoryStream(data, writable: false));
        }
    }
}
