using System.Diagnostics;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Core.Hosting;
#if DEBUG
using Aibou.Development;
#endif
using Aibou.Physics;
using Aibou.Platform.Web;
using Aibou.Plugin.Jolt;
using Aibou.Rendering;
using Aibou.RHI.WebGpu;
using Aibou.Samples.Shared.Showcase;
using Aibou.World;

namespace Aibou.Samples.WebDemo;

/// <summary>
/// Browser WebAssembly host entry point hosting the real <see cref="RendererSubsystem"/> and shared
/// <see cref="ShowcaseRunner"/> scenes over WebGPU, .NET 11 MT-WASM, and Jolt 3D physics.
/// </summary>
[SupportedOSPlatform("browser")]
public static partial class WebDemoApp
{
    private const string SeedSanMemoryUri = "aibou-mem://Seed-san.vrm";

    private static readonly InMemoryBytesContentProvider _memProvider = new();
    private static IAibouHost? _host;
    private static RendererSubsystem? _renderer;
    private static ShowcaseRunner? _runner;
    private static uint _width;
    private static uint _height;

    [JSExport]
    public static Task Initialize(int width, int height)
    {
        _width = (uint)System.Math.Max(1, width);
        _height = (uint)System.Math.Max(1, height);

        _host = AibouHostBuilder.Create()
#if DEBUG
            .AddDevelopmentHotReload(o => o.OnReloadError = Console.Error.WriteLine)
#endif
            .UseWebPlatform(o =>
            {
                o.Title = "Aibou Engine — WebGPU Showcase";
                o.Width = _width;
                o.Height = _height;
            })
            .UseWebGpuRHI(o =>
            {
                o.CanvasElementId = "aibou-canvas";
                o.InitialWidth = _width;
                o.InitialHeight = _height;
                o.Bridge = new BrowserWebGpuBridge();
            })
            .AddContentSystem()
            .AddContentProvider(_ => _memProvider)
            .AddAnimationSystem()
            .AddStandard3DRenderer(o =>
            {
                // Pre-size statically provisioned GPU instance/draw buffers (>=32k instances, >=64k draws)
                // so switching to the 22.9k-object Skyline / 1,000-VRM Battle showcase scene never drops draws.
                Aibou.Benchmarks.Core.StressScene.ReserveStressCapacity(o);
                o.Width = _width;
                o.Height = _height;
                o.EnableClusteredLighting = false;
                o.MaxShadowedSpotLights = 2;
                o.LocalShadowAtlasSize = 1024;
                o.ShadowMapSize = 1024;
                o.EnableSky = true;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
                o.EnableBloom = true;
                o.EnableFxaa = false;
                o.EnableTemporalJitter = false;
            })
            .AddWorld(maxEntities: 2048)
            .AddWorldRendering()
            .UsePlugin<JoltPhysicsPlugin>()
            .Build();

        _host.Start();

        _renderer = _host.Services.GetRequiredService<RendererSubsystem>();
        var content = _host.Services.GetRequiredService<ContentManager>();
        var world = _host.Services.GetRequiredService<EntityWorld>();
        var physics = _host.Services.GetService<IPhysicsWorld3D>();
        var animation = _host.Services.GetService<IAnimationSystem>();

        var ctx = new ShowcaseContext
        {
            Renderer = _renderer,
            Content = content,
            World = world,
            Physics = physics,
            Animation = animation,
            VrmDownloadPending = true
        };
        _runner = new ShowcaseRunner(ctx, initialSceneIndex: 0);
        return Task.CompletedTask;
    }

    [JSExport]
    public static Task RegisterVrmBytes(byte[] vrmBytes)
    {
        if (_runner is null)
        {
            return Task.CompletedTask;
        }

        if (vrmBytes.Length > 0)
        {
            _memProvider.RegisterBytes(SeedSanMemoryUri, vrmBytes);
            // This single close-up model doesn't need CPU mip generation on its first WebGPU frame.
            _runner.Context.PreloadAvatar(SeedSanMemoryUri, generateTextureMips: false);
        }
        _runner.Context.VrmDownloadPending = false;
        return Task.CompletedTask;
    }

    [JSExport]
    public static Task SelectScene(int index)
    {
        _runner?.SelectScene(index);
        return Task.CompletedTask;
    }

    [JSExport]
    public static Task NextScene()
    {
        _runner?.NextScene();
        return Task.CompletedTask;
    }

    [JSExport]
    public static Task TriggerPrimaryAction()
    {
        _runner?.TriggerPrimaryAction();
        return Task.CompletedTask;
    }

    [JSExport]
    public static Task TogglePause()
    {
        _runner?.TogglePause();
        return Task.CompletedTask;
    }

    [JSExport]
    public static Task ResetCamera()
    {
        _runner?.ResetCamera();
        return Task.CompletedTask;
    }

    [JSExport]
    public static Task<double> StepFrame(float dt, float yaw, float pitch, float distance, int width, int height)
    {
        if (_host is null || _renderer is null || _runner is null)
        {
            return Task.FromResult(0.0);
        }

        long t0 = Stopwatch.GetTimestamp();

        uint w = (uint)System.Math.Max(1, width);
        uint h = (uint)System.Math.Max(1, height);
        if (w != _width || h != _height)
        {
            _width = w;
            _height = h;
            _renderer.Resize(w, h);
        }

        _runner.Context.Yaw = yaw;
        _runner.Context.Pitch = pitch;
        _runner.Context.Distance = distance;
        _runner.StepFrame(_host, dt);

        return Task.FromResult((Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency);
    }

    [JSExport]
    public static Task<float> GetCameraYaw() => Task.FromResult(_runner?.Context.Yaw ?? 0.55f);

    [JSExport]
    public static Task<float> GetCameraPitch() => Task.FromResult(_runner?.Context.Pitch ?? 0.36f);

    [JSExport]
    public static Task<float> GetCameraDistance() => Task.FromResult(_runner?.Context.Distance ?? 16.0f);

    [JSExport]
    public static Task<string> GetActiveSceneName() => Task.FromResult(_runner?.ActiveScene.DisplayName ?? "Loading");

    [JSExport]
    public static Task<int> GetEntityCount() => Task.FromResult(_runner?.ActiveEntityCount ?? 0);

    [JSExport]
    public static Task<int> GetProcessorCount() => Task.FromResult(Environment.ProcessorCount);
}

