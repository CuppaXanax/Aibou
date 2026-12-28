using System.Diagnostics;
using System.Numerics;
using Aibou.Content;
using Aibou.Core.Deformation;
using Aibou.Core.Hosting;
using Aibou.GameTest.Rendering;
using Aibou.Platform;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.Rendering.Dynamic;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using RendererShowcase;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]

bool benchmark = args.Contains("--benchmark");
bool capture = args.Contains("--capture");
int frames = 60;
int index = Array.IndexOf(args, "--frames");
if (index >= 0 && (index + 1 >= args.Length || !int.TryParse(args[index + 1], out frames) || frames < 1))
{
    Console.Error.WriteLine("Expected --frames followed by a positive integer.");
    return 1;
}

int modeIndex = Array.IndexOf(args, "--mode");
HybridLightingMode mode = default;
if (modeIndex >= 0 && (modeIndex + 1 >= args.Length ||
    !Enum.TryParse(args[modeIndex + 1], true, out mode) || !Enum.IsDefined(mode)))
{
    Console.Error.WriteLine("Expected --mode performance|quality|native|cinematic.");
    return 1;
}
double targetMs = 0;
bool fullHd = args.Contains("--1080p") || modeIndex >= 0;
bool windowed = !benchmark && !capture;
bool upscale = !benchmark && !fullHd;
uint width = fullHd ? 1920u : benchmark ? 480u : 960u;
uint height = fullHd ? 1080u : benchmark ? 270u : 540u;
var builder = AibouHostBuilder.Create();
if (windowed)
{
    builder.UseWindowsPlatform(o =>
    {
        o.Title = "GILT / Lantern Court  |  WASD fly  |  Arrows orbit/zoom  |  Space rise  |  G lighting  |  Esc quit";
        o.Width = width;
        o.Height = height;
        o.Resizable = false;
    });
}
var rig = new Firefly();
using var host = builder.UseD3D12RHI(o =>
    {
        o.InitialWidth = width;
        o.InitialHeight = height;
    })
    .AddSingleton<IDeformationProvider>(rig)
    .AddContentSystem()
    .AddStandard3DRenderer(o =>
    {
        o.Width = width;
        o.Height = height;
        o.VSync = windowed;
        if (upscale)
        {
            o.InternalWidth = 640;
            o.InternalHeight = 360;
        }
        o.EnableProbeGi = false;
        o.EnableTaa = o.EnableTemporalJitter = true;
        o.TaaSharpening = 0.05f;
        o.EnableFxaa = o.EnableFxaaAfterTaa = true;
        o.EnableBloom = true;
        o.EnableDynamicLighting = o.EnableHybridReflections = true;
        o.AddPathTracing();
        o.EnableAtmosphere = true;
        o.ShadowMapSize = benchmark || upscale ? 512u : 1024u;
        o.ShadowDistance = 24;
        o.MaxShadowedSpotLights = 0;
        if (modeIndex >= 0)
        {
            targetMs = HybridLightingBudget.Configure1080p(o, mode);
        }
    }).Build();
host.Start();
var renderer = host.Services.GetRequiredService<RendererSubsystem>();
var device = host.Services.GetRequiredService<IRHIDevice>();
var content = host.Services.GetRequiredService<ContentManager>();
var scene = renderer.Scene;
scene.Camera = CameraState.CreateDefault(width, height);
var court = new Court(scene, content, rig);
using var lighting = new DynamicLightingRenderer((int)renderer.Options.RenderWidth, (int)renderer.Options.RenderHeight);
lighting.BindScene(scene, content, new Vector3(.12f, .19f, .36f), rig);
scene.SetDynamicLighting(0, lighting);
Console.WriteLine($"{device.BackendName} / {device.Capabilities.AdapterName} | {width}x{height} | GI {renderer.GetDynamicLightingRuntimePath()}");
if (renderer.Options.HybridLighting is { } budget)
{
    Console.WriteLine($"{mode} target={targetMs:F2} ms raster={renderer.Options.RenderWidth}x{renderer.Options.RenderHeight} GI={budget.Width}x{budget.Height} bounces={budget.Bounces} candidates={budget.Candidates} refresh={budget.RefreshPeriod} reflectionRayQueries={renderer.Options.HybridReflectionRayQueries}");
}
Console.WriteLine(string.Join(" ", renderer.RenderGraphPasses.Select(p => p.Name)));
try
{
    if (benchmark)
    {
        Measure("moving-camera", move: true, animate: false);
        Measure("animated-character", move: false, animate: true);
        court.AddDenseGarden();
        Measure("dense", move: true, animate: true);
    }
    else if (capture)
    {
        for (int i = 0; i < 24; i++)
        {
            court.Animate(i / 60f);
            host.Tick(1f / 60);
        }
        device.WaitIdle();
        Save("lantern-court");
    }
    else
    {
        var platform = host.Services.GetRequiredService<IPlatformSubsystem>();
        var clock = Stopwatch.StartNew();
        bool dynamicEnabled = true;
        int remaining = index >= 0 ? frames : -1;
        while (remaining != 0 && !platform.Window.IsClosing && !platform.Input.WasKeyPressed(KeyCode.Escape))
        {
            float dt = Math.Clamp((float)clock.Elapsed.TotalSeconds, .00001f, .1f);
            clock.Restart();
            if (platform.Input.WasKeyPressed(KeyCode.G))
            {
                dynamicEnabled = !dynamicEnabled;
                scene.SetDynamicLighting(0, dynamicEnabled ? lighting : null);
                scene.ResetMotionHistory();
            }
            court.Play(platform.Input, dt);
            host.Tick(dt);
            if (remaining > 0)
            {
                remaining--;
            }
        }
    }
}
finally
{
    device.WaitIdle();
    scene.SetDynamicLighting(0, null);
}
return 0;

void Measure(string name, bool move, bool animate)
{
    const int warmup = 12;
    double[] times = new double[frames];
    Dictionary<string, List<double>> gpu = new(StringComparer.Ordinal);
    void Record(string label, double milliseconds)
    {
        if (milliseconds <= 0 || !double.IsFinite(milliseconds))
        {
            return;
        }
        if (!gpu.TryGetValue(label, out var samples))
        {
            samples = new(frames);
            gpu.Add(label, samples);
        }
        samples.Add(milliseconds);
    }
    DynamicLightingDiagnostics startState = default;
    scene.ResetMotionHistory();
    for (int i = -warmup; i < frames; i++)
    {
        if (i == 0)
        {
            startState = lighting.Diagnostics;
        }
        long start = Stopwatch.GetTimestamp();
        Render(i + warmup);
        if (i >= 0)
        {
            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Record("frame", device.LastGpuFrameTimeMs);
            foreach (var pass in device.GetLastGpuPassTimings())
            {
                Record(pass.Name, pass.DurationMs);
            }
        }
    }
    Array.Sort(times);
    double Percentile(double q) => times[(int)Math.Ceiling(q * frames) - 1];
    Console.WriteLine($"{name}: warmup={warmup} frames={frames} synchronized wall ms p50={Percentile(.50):F3} p95={Percentile(.95):F3}");
    if (targetMs > 0)
    {
        Console.WriteLine($"wall p95 target {targetMs:F2} ms: {(Percentile(.95) <= targetMs ? "PASS" : "MISS")}");
    }
    foreach (var (label, samples) in gpu)
    {
        samples.Sort();
        Console.WriteLine($"GPU {label} n={samples.Count} ms p50={samples[(samples.Count - 1) / 2]:F3} p95={samples[(int)Math.Ceiling(.95 * samples.Count) - 1]:F3}");
    }
    if (!gpu.ContainsKey("DynamicLightingPass"))
    {
        Console.WriteLine("GPU DynamicLightingPass timestamps unavailable");
    }
    Console.WriteLine($"instances={scene.ActiveInstanceCount} pointLights={scene.PointLightCount} sun=1 draws={renderer.DrawCallsLastFrame} shadows={renderer.ShadowDrawsLastFrame} dropped={renderer.DrawsDroppedLastFrame} skinnedDropped={renderer.SkinnedDrawsDroppedLastFrame} pose={rig.Version}");
    var end = lighting.Diagnostics;
    Console.WriteLine($"GI={renderer.GetDynamicLightingRuntimePath()} historyFrames={end.GpuHistoryFrames} animatedTriangles={end.AnimatedTriangleCount} snapshotApproximations={end.ApproximateInstanceCount} omitted={end.UnsupportedInstanceCount} residentBytes={end.GpuResidentBytes}");
    foreach (string fallback in lighting.Fallbacks)
    {
        Console.WriteLine($"GI fallback: {fallback}");
    }
    Console.WriteLine($"measured refits: scene={end.GeometryRefits - startState.GeometryRefits} gpu={end.GpuRefits - startState.GpuRefits}");
    if (!lighting.GpuHistoryAvailable || end.GpuHistoryFrames < 2 || end.UnsupportedInstanceCount != 0 ||
        end.ApproximateInstanceCount != 0 ||
        renderer.DrawsDroppedLastFrame != 0 || renderer.SkinnedDrawsDroppedLastFrame != 0 ||
        (animate && (end.AnimatedTriangleCount == 0 || end.GeometryRefits - startState.GeometryRefits != frames ||
            end.GpuRefits - startState.GpuRefits != frames)))
    {
        throw new InvalidOperationException($"Incomplete render or motion history in {name}.");
    }
    if (capture)
    {
        Save(name);
        Render(warmup + frames);
        Save(name + "-next");
    }

    void Render(int frame)
    {
        float t = frame / 60f;
        court.Orbit(move ? .65f * MathF.Sin(t * 1.8f) : 0);
        if (animate)
        {
            court.Animate(t);
        }
        host.Tick(1f / 60);
        device.WaitIdle();
    }
}

void Save(string name)
{
    string folder = Path.Combine("artifacts", "RendererShowcase");
    if (modeIndex >= 0)
    {
        folder = Path.Combine(folder, mode.ToString());
    }
    Directory.CreateDirectory(folder);
    string path = Path.Combine(folder, name + ".png");
    if (!GameTestVisualCapture.TryCapturePng(device, path))
    {
        throw new IOException($"Could not capture {path}");
    }
    Console.WriteLine(path);
}
