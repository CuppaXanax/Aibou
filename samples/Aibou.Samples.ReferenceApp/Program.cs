using System.Numerics;
using System.Runtime.Versioning;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
#if DEBUG
using Aibou.Development;
#endif
using Aibou.Core.Memory;
using Aibou.Physics;
using Aibou.Platform;
using Aibou.Platform.Windows;
using Aibou.Plugin.Jolt;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.Samples.Shared;
using Aibou.Samples.Shared.Showcase;
using Aibou.World;
using Aibou.World.Components;

namespace Aibou.Samples.ReferenceApp;

[SupportedOSPlatform("windows10.0")]
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Contains("--window"))
        {
            return RunInteractiveWindow(args);
        }

        int frameCount = ParseIntArg(args, "--frames", 180);
        bool gcStress = args.Contains("--gc-stress");
        bool preferSoftware = args.Contains("--software");
        bool dumpFrame = args.Contains("--dump-frame");

        string assetDir = Path.Combine(AppContext.BaseDirectory, "assets");
        Directory.CreateDirectory(assetDir);
        string pbrPath = Path.Combine(assetDir, "brushed_gold.glb");
        string vrmPath = Path.Combine(assetDir, "aibou_avatar.vrm");

        if (!File.Exists(pbrPath))
        {
            File.WriteAllBytes(pbrPath, SampleAssetGenerator.GeneratePbrGltf2Glb());
        }

        if (!File.Exists(vrmPath))
        {
            File.WriteAllBytes(vrmPath, SampleAssetGenerator.GenerateVrm1HumanoidAvatar());
        }

        var profiler = new FrameProfiler(capacity: System.Math.Max(512, frameCount + 32));
        var customPass = new CustomOverlayRenderPass();

        using IAibouHost host = AibouHostBuilder.Create()
#if DEBUG
            .AddDevelopmentHotReload(o => o.OnReloadError = Console.Error.WriteLine)
#endif
            .UseD3D12RHI(opts =>
            {
                opts.InitialWidth = 1280;
                opts.InitialHeight = 720;
                opts.AdapterPreference = preferSoftware ? RHIAdapterPreference.Software : RHIAdapterPreference.Default;
            })
            .AddContentSystem(opts =>
            {
                opts.ContentRoot = assetDir;
                opts.CacheBudgetBytes = 256L * 1024 * 1024;
            })
            .AddContentProvider(_ => new ProceduralAssetContentProvider())
            .AddAnimationSystem()
            .AddRenderer(opts =>
            {
                opts.Width = 1280;
                opts.Height = 720;
                opts.Strategy = RenderStrategy.Hybrid;
                opts.EnableTemporalJitter = true;
            })
            .AddRenderPass(_ => customPass)
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();

        var rhi = host.Services.GetRequiredService<IRHIDevice>();
        var content = host.Services.GetRequiredService<IContentManager>();
        var animation = host.Services.GetRequiredService<IAnimationSystem>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        Console.WriteLine($"=== Aibou Reference Application ===");
        Console.WriteLine($"RHI Backend : {rhi.BackendName}");
        Console.WriteLine($"GPU Adapter : {rhi.Capabilities.AdapterName} (Software={rhi.Capabilities.IsSoftwareAdapter})");
        Console.WriteLine($"Capabilities: SM {rhi.Capabilities.ShaderModelMajor}.{rhi.Capabilities.ShaderModelMinor}, BindlessTier={rhi.Capabilities.BindlessTier}, RT={rhi.Capabilities.RayTracingTier}, MeshShader={rhi.Capabilities.MeshShaderTier}");
        Console.WriteLine($"RenderGraph : {renderer.RenderGraphPassesCount} passes registered (including custom app pass)");

        // Load glTF 2.0 PBR asset and VRM 1.0 humanoid avatar through the real content pipeline
        AssetHandle<AibouModel> pbrModelHandle = await content.LoadModelAsync("brushed_gold.glb");
        AssetHandle<AibouModel> vrmModelHandle = await content.LoadModelAsync("aibou_avatar.vrm");

        content.TryGetModel(pbrModelHandle, out var pbrModel);
        content.TryGetModel(vrmModelHandle, out var vrmModel);

        // Spawn 3 PBR instances at near, mid, and far distances to demonstrate conventional LOD selection
        uint pbrNearId = renderer.Scene.AddInstance(pbrModel!.Meshes[0], pbrModel.Materials[0], Matrix4x4.CreateTranslation(-1.4f, 0.2f, 0.5f));
        uint pbrMidId = renderer.Scene.AddInstance(pbrModel.Meshes[0], pbrModel.Materials[0], Matrix4x4.CreateTranslation(2.2f, 0.2f, -15.0f));
        uint pbrFarId = renderer.Scene.AddInstance(pbrModel.Meshes[0], pbrModel.Materials[0], Matrix4x4.CreateTranslation(-2.8f, 0.2f, -45.0f));

        // Create VRM 1.0 humanoid skeletal + morph animation instance via independent AnimationSubsystem
        var vrmAnimHandle = animation.CreateInstance(vrmModel!.Skeleton, morphTargetCount: 3, baseBoundRadius: 0.7f);
        animation.PlayClip(vrmAnimHandle, vrmModel.Animations[0], loop: true);
        var happy = vrmModel.Avatar.Expressions.FirstOrDefault(e => e.Name == "happy");
        foreach (var bind in happy?.MorphBinds ?? [])
        {
            if (bind.PrimitiveIndex == 0)
            {
                animation.SetMorphWeightOverride(vrmAnimHandle, bind.MorphIndex, bind.Weight * 0.75f);
            }
        }

        uint vrmInstanceId = renderer.Scene.AddInstance(
            vrmModel.Meshes[0],
            vrmModel.Materials[0],
            Matrix4x4.CreateTranslation(0.9f, 0.1f, 0.8f),
            deformation: vrmAnimHandle);

        // Kick off asynchronous asset loading from custom IContentProvider DURING active rendering!
        Task<AssetHandle<AibouModel>>? asyncLoadTask = null;
        bool asyncSpawned = false;
        int asyncSpawnFrame = -1;

        // Gameplay GC stress sink (only used when --gc-stress is passed)
        var gcStressRing = new byte[16][];

        for (int f = 0; f < frameCount; f++)
        {
            float t = f / 60.0f;

            // Orbit camera smoothly
            renderer.Scene.Camera.Position = new Vector3(MathF.Sin(t * 0.4f) * 4.2f, 1.35f, MathF.Cos(t * 0.4f) * 4.2f);
            renderer.Scene.Camera.Target = new Vector3(0f, 0.2f, -0.5f);

            // Rotate PBR hero instance
            renderer.Scene.UpdateTransform(pbrNearId, Matrix4x4.CreateRotationY(t * 0.8f) * Matrix4x4.CreateTranslation(-1.4f, 0.2f, 0.5f));

            // Trigger async content load on frame 5 while rendering continues
            if (f == 5)
            {
                asyncLoadTask = content.LoadModelAsync("aibou-proc://async_crystal.glb");
            }
            else if (!asyncSpawned && asyncLoadTask is not null && asyncLoadTask.IsCompletedSuccessfully)
            {
                if (content.TryGetModel(asyncLoadTask.Result, out var asyncModel) && asyncModel is not null)
                {
                    renderer.Scene.AddInstance(asyncModel.Meshes[0], asyncModel.Materials[0], Matrix4x4.CreateTranslation(0f, 1.4f, -1.2f));
                    asyncSpawned = true;
                    asyncSpawnFrame = f;
                }
            }

            if (gcStress)
            {
                // Allocation-heavy gameplay simulation (~2 MiB/frame managed churn)
                gcStressRing[f & 15] = new byte[2 * 1024 * 1024];
            }

            host.Tick(1.0 / 60.0);
        }

        rhi.WaitIdle();

        // Verify LOD selection across near/mid/far instances
        renderer.Scene.TryGetInstance(pbrNearId, out var nearInst);
        renderer.Scene.TryGetInstance(pbrMidId, out var midInst);
        renderer.Scene.TryGetInstance(pbrFarId, out var farInst);

        // Verify backbuffer pixels via GPU readback
        byte[] pixels = new byte[1280 * 720 * 4];
        bool readbackOk = rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), pixels, out uint rw, out uint rh);
        long nonBlackPixels = 0;
        if (readbackOk)
        {
            for (int i = 0; i < pixels.Length; i += 4)
            {
                if (pixels[i] > 5 || pixels[i + 1] > 5 || pixels[i + 2] > 5)
                {
                    nonBlackPixels++;
                }
            }
            if (dumpFrame)
            {
                string ppmPath = Path.Combine(AppContext.BaseDirectory, "aibou_frame.ppm");
                WritePpm(ppmPath, pixels, (int)rw, (int)rh);
                Console.WriteLine($"Saved frame : {ppmPath}");
            }
        }

        var summary = profiler.ComputeSummary(warmupFramesToSkip: System.Math.Min(20, frameCount / 4));
        var gpuStats = host.MemoryBudgets.GetStats(MemoryDomain.GpuResident);
        var arenaStats = host.MemoryBudgets.GetStats(MemoryDomain.UnmanagedArena);

        Console.WriteLine();
        Console.WriteLine("=== Verification Summary ===");
        Console.WriteLine($"Custom Pass Executed : {customPass.ExecutedFrames}/{frameCount} frames");
        Console.WriteLine($"Async Asset Streamed : {asyncSpawned} (completed on frame {asyncSpawnFrame})");
        Console.WriteLine($"LOD Selection        : Near=LOD{nearInst.LastSelectedLod}, Mid=LOD{midInst.LastSelectedLod}, Far=LOD{farInst.LastSelectedLod}");
        Console.WriteLine($"GPU Readback         : ok={readbackOk} ({rw}x{rh}), litPixels={nonBlackPixels:N0}");
        Console.WriteLine($"RenderGraph Barriers : {renderer.RenderGraphBarriersLastFrame}/frame, DrawCalls={renderer.DrawCallsLastFrame}/frame");
        Console.WriteLine($"Memory Domains       : GPU Resident={gpuStats.CurrentBytes / 1024.0:F1} KiB, Arena={arenaStats.CurrentBytes / 1024.0:F1} KiB");
        Console.WriteLine();
        Console.WriteLine($"=== Performance ({(gcStress ? "GC-STRESS 2MiB/frame" : "STEADY-STATE")}) ===");
        Console.WriteLine($"Samples              : {summary.SampleCount} frames (post-warmup)");
        Console.WriteLine($"CPU Frame Time       : avg={summary.AvgFrameMs:F3} ms | p50={summary.P50FrameMs:F3} ms | p95={summary.P95FrameMs:F3} ms | p99={summary.P99FrameMs:F3} ms | max={summary.MaxFrameMs:F3} ms");
        Console.WriteLine($"GPU Frame Time (last): {rhi.LastGpuFrameTimeMs:F3} ms");
        Console.WriteLine($"Engine Managed Alloc : total={summary.TotalManagedAllocatedBytes} B | max/frame={summary.SteadyStateMaxFrameAllocatedBytes} B");
        Console.WriteLine($"GC Collections       : Gen0={summary.TotalGen0Collections}, Gen1={summary.TotalGen1Collections}, Gen2={summary.TotalGen2Collections}");

        return 0;
    }

    private static int RunInteractiveWindow(string[] args)
    {
        string vrmPath = ParseStringArg(args, "--vrm", Path.Combine("assets", "Seed-san.vrm"));
        bool preferSoftware = args.Contains("--software");
        int initialScene = ParseIntArg(args, "--scene", 0);
        const uint width = 1280;
        const uint height = 720;

        string contentRoot = File.Exists(vrmPath)
            ? (Path.GetDirectoryName(Path.GetFullPath(vrmPath)) ?? AppContext.BaseDirectory)
            : AppContext.BaseDirectory;

        // Stay strictly on the creating OS thread (no await) so Win32 PeekMessageW pumps this HWND's queue.
        using IAibouHost host = AibouHostBuilder.Create()
#if DEBUG
            .AddDevelopmentHotReload(o => o.OnReloadError = Console.Error.WriteLine)
#endif
            .UseWindowsPlatform(opts =>
            {
                opts.Title = "Aibou Engine — Direct3D 12 Showcase | [1-5]/Tab Scene, Space Action, P Pause, R Reset, Drag Orbit, Wheel Zoom, F5 Reload, ESC Exit";
                opts.Width = width;
                opts.Height = height;
                opts.Resizable = true;
            })
            .UseD3D12RHI(opts =>
            {
                opts.InitialWidth = width;
                opts.InitialHeight = height;
                opts.AdapterPreference = preferSoftware ? RHIAdapterPreference.Software : RHIAdapterPreference.Default;
            })
            .AddContentSystem(opts =>
            {
                opts.ContentRoot = contentRoot;
            })
            .AddAnimationSystem()
            .AddStandard3DRenderer(opts =>
            {
                // Pre-size statically provisioned GPU instance/draw buffers (>=32k instances, >=64k draws)
                // so switching to the 22.9k-object Skyline / 1,000-VRM Battle showcase scene never drops draws.
                Aibou.Benchmarks.Core.StressScene.ReserveStressCapacity(opts);
                opts.Width = width;
                opts.Height = height;
                opts.EnableClusteredLighting = true;
                opts.MaxShadowedSpotLights = 4;
                opts.LocalShadowAtlasSize = 2048;
                opts.EnableSky = true;
                opts.EnableSsao = true;
                opts.EnableProbeGi = false;
                opts.EnableBloom = true;
                opts.EnableFxaa = true;
                opts.EnableTemporalJitter = false;
            })
            .AddUiOverlay()
            .AddWorld(maxEntities: 2048)
            .AddWorldRendering()
            .UsePlugin<JoltPhysicsPlugin>()
            .Build();

        host.Start();

        var platform = host.Services.GetRequiredService<IPlatformSubsystem>();
        var rhi = host.Services.GetRequiredService<IRHIDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var world = host.Services.GetRequiredService<EntityWorld>();
        var physics = host.Services.GetService<IPhysicsWorld3D>();
        var animation = host.Services.GetService<IAnimationSystem>();

        // Bind D3D12 swapchain to the platform window HWND
        rhi.ConfigureSwapChain(platform.Window.NativeHandle, platform.Window.Width, platform.Window.Height);

        var ctx = new ShowcaseContext
        {
            Renderer = renderer,
            Content = content,
            World = world,
            Physics = physics,
            Animation = animation
        };
        if (File.Exists(vrmPath))
        {
            ctx.PreloadAvatar(Path.GetFullPath(vrmPath));
        }

        var overlay = host.Services.GetRequiredService<UiOverlayPass>();
        var runner = new ShowcaseRunner(ctx, initialSceneIndex: initialScene);

        Console.WriteLine($"Launching unified Aibou Showcase on {rhi.Capabilities.AdapterName} (DPI={platform.Window.DpiScale:F2}x)");
        Console.WriteLine("  [1] Clustered Lights  [2] ShaderGraph Orb  [3] Jolt 3D Tower  [4] Anime / MToon  [5] ECS Swarm");
        Console.WriteLine("  [Tab] Next Scene  [Space] Primary Action / Cannonball  [P] Pause  [R] Reset Camera  [F5] Reload Shaders  [ESC] Exit");
        Console.WriteLine($"Active scene: [{runner.ActiveSceneIndex + 1}] {runner.ActiveScene.DisplayName}");

        bool userInteracted = false;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        double lastTime = sw.Elapsed.TotalSeconds;

        while (!platform.Window.IsClosing)
        {
            double now = sw.Elapsed.TotalSeconds;
            double dt = System.Math.Clamp(now - lastTime, 0.0001, 0.05);
            lastTime = now;

            if (platform.Window.TryConsumeResize(out uint newW, out uint newH))
            {
                renderer.Resize(newW, newH);
            }

            var input = platform.Input;
            if (input.WasKeyPressed(KeyCode.Escape))
            {
                break;
            }

            if (input.WasKeyPressed(KeyCode.F5))
            {
                renderer.ReloadShaders();
                Console.WriteLine("Reloaded shaders live.");
            }

            int prevScene = runner.ActiveSceneIndex;
            if (input.WasKeyPressed(KeyCode.D1))
            {
                runner.SelectScene(0);
                userInteracted = false;
            }
            else if (input.WasKeyPressed(KeyCode.D2))
            {
                runner.SelectScene(1);
                userInteracted = false;
            }
            else if (input.WasKeyPressed(KeyCode.D3))
            {
                runner.SelectScene(2);
                userInteracted = false;
            }
            else if (input.WasKeyPressed(KeyCode.D4))
            {
                runner.SelectScene(3);
                userInteracted = false;
            }
            else if (input.WasKeyPressed(KeyCode.D5))
            {
                runner.SelectScene(4);
                userInteracted = false;
            }
            else if (input.WasKeyPressed(KeyCode.D6))
            {
                runner.SelectScene(5);
                userInteracted = false;
            }
            else if (input.WasKeyPressed(KeyCode.Tab))
            {
                runner.NextScene();
                userInteracted = false;
            }

            if (runner.ActiveSceneIndex != prevScene)
            {
                Console.WriteLine($"Active scene: [{runner.ActiveSceneIndex + 1}] {runner.ActiveScene.DisplayName}");
            }

            if (input.WasKeyPressed(KeyCode.Space))
            {
                runner.TriggerPrimaryAction();
            }

            if (input.WasKeyPressed(KeyCode.P))
            {
                runner.TogglePause();
            }

            if (input.WasKeyPressed(KeyCode.R))
            {
                runner.ResetCamera();
                userInteracted = false;
            }

            if (input.IsMouseButtonDown(MouseButton.Left))
            {
                userInteracted = true;
                ctx.Yaw -= input.MouseDelta.X * 0.008f;
                ctx.Pitch = System.Math.Clamp(ctx.Pitch + input.MouseDelta.Y * 0.006f, -1.25f, 1.25f);
            }

            var pad = input.GetGamepad(0);
            if (pad.Connected && pad.RightStick.LengthSquared() > 0.01f)
            {
                userInteracted = true;
                ctx.Yaw -= pad.RightStick.X * (float)dt * 2.0f;
                ctx.Pitch = System.Math.Clamp(ctx.Pitch - pad.RightStick.Y * (float)dt * 1.5f, -1.25f, 1.25f);
            }

            if (MathF.Abs(input.ScrollWheelDelta) > 0.001f)
            {
                ctx.Distance = System.Math.Clamp(ctx.Distance - input.ScrollWheelDelta * 0.6f, 1.5f, 65.0f);
            }

            if (!userInteracted)
            {
                ctx.Yaw += (float)dt * 0.22f;
            }

            if (runner.ActiveScene is AnimeMToonShowcaseScene { Loading: true })
            {
                overlay.DrawText(new(24, 24), "LOADING AVATAR...", Aibou.Core.Math.Color4.White, 2);
            }

            runner.StepFrame(host, (float)dt);
        }

        rhi.WaitIdle();
        return 0;
    }

    private static string ParseStringArg(string[] args, string flag, string defaultValue)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == flag)
            {
                return args[i + 1];
            }
        }
        return defaultValue;
    }

    private static int ParseIntArg(string[] args, string flag, int defaultValue)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == flag && int.TryParse(args[i + 1], out int val))
            {
                return val;
            }
        }
        return defaultValue;
    }

    private static void WritePpm(string path, byte[] rgba, int width, int height)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var bw = new BinaryWriter(fs);
        bw.Write(System.Text.Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n"));
        for (int i = 0; i < rgba.Length; i += 4)
        {
            bw.Write(rgba[i]);
            bw.Write(rgba[i + 1]);
            bw.Write(rgba[i + 2]);
        }
    }
}
