using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.GameTest.Rendering;
using Aibou.Platform;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.World;
using static Aibou.Benchmarks.MmoArenaNetwork;

namespace Aibou.Benchmarks;

internal sealed class MmoArenaBenchmarkRunner
{
    private readonly IAibouHost _host;
    private readonly MmoArenaNetwork _game;
    private readonly MmoArenaScene _scene;
    private readonly RendererSubsystem _renderer;
    private readonly UiOverlayPass _hud;
    private readonly IRhiDevice _rhi;
    private double _accumulator, _fps, _kbps;
    private long _lastBytes, _lastAlloc, _alloc, _lastTime;
    private int _frames;
    private uint _lastTick;

    internal static void Run(bool windowed, string? capture)
    {
        uint width = windowed ? 1280u : 1920u, height = windowed ? 720u : 1080u;
        var avatar = Core.BenchmarkAssetResolver.TryFindRepoAsset("Seed-san.vrm");
        Console.WriteLine($"100-Player Live MMO Arena | D3D12 {width}x{height} | {avatar ?? "procedural animated VRM"}");
        var builder = AibouHostBuilder.Create();
        if (windowed)
        {
            builder.UseWindowsPlatform(o =>
            {
                o.Title = "Aibou | MMO Arena | UDP + AEAD   WASD / Shift / Space   Drag orbit / Wheel zoom / F follow / Esc exit";
                o.Width = width;
                o.Height = height;
                o.Resizable = true;
            });
        }
        using var host = builder.UseD3D12Rhi(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
            })
            .AddContentSystem(o => o.ContentRoot = Path.GetDirectoryName(avatar) ?? AppContext.BaseDirectory)
            .AddContentProvider(_ => new AnimeCrowdBenchmarkRunner.SyntheticVrmProvider())
            .AddAnimationSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.MaxSceneInstances = 8192;
                o.MaxDrawsPerFrame = 16384;
                o.MaxSkinnedPalettesPerFrame = 1024;
                o.EnableTemporalJitter = false;
                o.ShadowDistance = 60;
                o.OutlineMaxDistance = 22;
                o.HairShadowMaxDistance = 16;
                o.SmallFeatureMinScreenRadiusPx = 2;
                o.UseGlobalIllumination(false).UseStylizedNpr(screenSpaceOutlines: false)
                    .UsePostProcessing(bloom: true, fxaa: true);
            })
            .AddUiOverlay()
            .AddWorld(maxEntities: 2048)
            .AddWorldRendering()
            .Build();
        host.Start();
        using var game = new MmoArenaNetwork();
        Console.WriteLine("101 UDP sockets | 127.0.0.1 | 100 authenticated ChaCha20-Poly1305 sessions");
        var runner = new MmoArenaBenchmarkRunner(host, game, avatar);
        if (windowed)
        {
            runner.Window(host.Services.GetRequiredService<IPlatformSubsystem>());
        }
        else
        {
            runner.Measure(capture);
        }
    }

    private MmoArenaBenchmarkRunner(IAibouHost host, MmoArenaNetwork game, string? avatar)
    {
        _game = game;
        _host = host;
        _renderer = host.Services.GetRequiredService<RendererSubsystem>();
        _hud = host.Services.GetRequiredService<UiOverlayPass>();
        _rhi = host.Services.GetRequiredService<IRhiDevice>();
        _scene = new MmoArenaScene(host, _renderer, avatar);
        _lastTime = Stopwatch.GetTimestamp();
        _lastAlloc = GC.GetTotalAllocatedBytes(precise: true);
    }

    private void Window(IPlatformSubsystem platform)
    {
        var window = platform.Window;
        var input = platform.Input;
        _rhi.ConfigureSwapChain(window.NativeHandle, window.Width, window.Height);
        long last = Stopwatch.GetTimestamp();
        while (!window.IsClosing && !input.WasKeyPressed(KeyCode.Escape))
        {
            if (window.TryConsumeResize(out uint w, out uint h) && w > 0 && h > 0)
            {
                _renderer.Resize(w, h);
            }

            long now = Stopwatch.GetTimestamp();
            double dt = Math.Clamp(Stopwatch.GetElapsedTime(last, now).TotalSeconds, .0001, .1);
            last = now;
            _scene.Control(input);
            Frame(dt, input);
        }
        _rhi.WaitIdle();
    }

    private void Frame(double dt, IInputState? input = null)
    {
        _accumulator += dt;
        Vector2 direction = default;
        if (input is not null)
        {
            if (input.IsKeyDown(KeyCode.W))
            {
                direction.Y--;
            }

            if (input.IsKeyDown(KeyCode.S))
            {
                direction.Y++;
            }

            if (input.IsKeyDown(KeyCode.A))
            {
                direction.X--;
            }

            if (input.IsKeyDown(KeyCode.D))
            {
                direction.X++;
            }
        }
        while (_accumulator >= Dt)
        {
            _game.Step(direction, input?.IsKeyDown(KeyCode.Shift) == true, input?.IsKeyDown(KeyCode.Space) == true);
            _accumulator -= Dt;
        }
        double time = _game.Tick + _accumulator / Dt;
        _game.Display.Sample(time);
        _scene.Draw(_game.Display, (float)(time * Dt));
        MmoArenaHud.Draw(_hud, _renderer, _game.Display, _fps, _kbps, _alloc);
        _host.Tick(dt);

        if (++_frames >= 20 && _game.Tick > _lastTick)
        {
            long now = Stopwatch.GetTimestamp();
            long alloc = GC.GetTotalAllocatedBytes(precise: true);
            long bytes = _game.GetTraffic().FramedBytes;
            _fps = _frames / Stopwatch.GetElapsedTime(_lastTime, now).TotalSeconds;
            _alloc = (alloc - _lastAlloc) / _frames;
            _kbps = (bytes - _lastBytes) / (1000 * Players * (_game.Tick - _lastTick) * Dt);
            _lastTime = now;
            _lastAlloc = alloc;
            _lastBytes = bytes;
            _lastTick = _game.Tick;
            _frames = 0;
        }
    }

    private void Measure(string? capture)
    {
        const int frames = BenchmarkPassReport.MeasuredFrames;
        Console.WriteLine("60 Hz simulation | 20 Hz delta snapshots | 10 Hz radar | 50 ms RTT, +/-10 ms jitter, 2% loss");
        var gpu = new double[frames];
        // Fill both projectile slots for every player and settle the animation/render caches.
        for (int i = 0; i < 150; i++)
        {
            Frame(Dt);
        }

        _rhi.WaitIdle();
        _game.Verify();
        var view = _game.Display;
        var before = _game.GetTraffic();
        long server = _game.ServerTime, bots = _game.BotTime;
        long recovered = _game.Recovered, corrections = view.CorrectionsMeasured;
        double error = view.ErrorCm, waits = 0;
        int draws = 0, dropped = 0, latency = _rhi.FrameLatency;
        long allocated = GC.GetTotalAllocatedBytes(precise: true);
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < frames; i++)
        {
            Frame(Dt);
            if (i >= latency)
            {
                gpu[i - latency] = _rhi.LastGpuFrameTimeMs;
            }

            waits += _rhi.LastFrameFenceWaitMs;
            draws += _renderer.DrawCallsLastFrame;
            dropped += _renderer.DrawsDroppedLastFrame + _renderer.SkinnedDrawsDroppedLastFrame + _hud.DroppedQuadsLastFrame;
        }
        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        _rhi.WaitIdle();
        double fps = frames / Stopwatch.GetElapsedTime(start).TotalSeconds;
        allocated = GC.GetTotalAllocatedBytes(precise: true) - allocated;
        double serverMs = (_game.ServerTime - server) * 1000.0 / Stopwatch.Frequency / frames;
        double botsMs = (_game.BotTime - bots) * 1000.0 / Stopwatch.Frequency / frames;
        double cpuMs = (elapsed - waits) / frames - serverMs - botsMs;
        var after = _game.GetTraffic();
        const double divisor = 1000 * Players * frames * Dt;
        double kbps = (after.FramedBytes - before.FramedBytes) / divisor;
        double payload = (after.Payload - before.Payload) / divisor;
        double ipv4 = (after.IPv4Bytes - before.IPv4Bytes) / divisor;
        long lost = after.Dropped - before.Dropped;
        recovered = _game.Recovered - recovered;
        corrections = view.CorrectionsMeasured - corrections;
        error = (view.ErrorCm - error) / corrections;
        _game.Verify();
        if (dropped != 0 || _hud.QuadsDrawnLastFrame == 0 || draws == 0 || corrections == 0)
        {
            throw new InvalidOperationException($"Incomplete arena workload: {dropped} drops, {draws} draws, {corrections} reconciliations.");
        }

        if (capture is not null && !GameTestVisualCapture.TryCapturePng(_rhi, capture))
        {
            throw new InvalidOperationException("Could not read the arena backbuffer.");
        }

        // GPU timestamps lag the submission by FrameLatency. Drain outside the measured interval.
        for (int i = 0; i < latency; i++)
        {
            Frame(Dt);
            gpu[frames - latency + i] = _rhi.LastGpuFrameTimeMs;
        }
        _rhi.WaitIdle();
        Array.Sort(gpu);
        if (gpu[0] <= 0)
        {
            throw new InvalidOperationException("D3D12 GPU timestamps unavailable.");
        }

        Console.WriteLine("| Server tick ms | 99 bots ms | Client #0 CPU ms | GPU avg / p99 ms | FPS | KB/s/client | Lost / recovered | Error cm | Draws | Alloc/60f |");
        Console.WriteLine("|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"| {serverMs:F3} | {botsMs:F3} | {cpuMs:F3} | {gpu.Average():F3} / {gpu[^1]:F3} | {fps:F1} | {kbps:F2} | {lost} / {recovered} | {error:F3} | {(double)draws / frames:F0} | {allocated} B |"));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"UDP data sent / authenticated: {after.Sent - before.Sent} / {after.Received - before.Received}. KB/s/client per simulated second (both ways): payload {payload:F2}, AEAD framed {kbps:F2}, estimated with UDP/IPv4 {ipv4:F2}."));
        Console.WriteLine($"Conditioner drops / input packets recovered by redundancy; mean pre-replay error over {corrections} matching ticks.");
    }
}
