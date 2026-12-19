using System.Diagnostics;
using System.Numerics;
using Aibou.Audio;
using Aibou.Audio.Windows;
using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.Input;
using Aibou.Platform;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Lamplighters.Game;
using Lamplighters.Players;
using Lamplighters.Presentation;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]

namespace Lamplighters;

static class Program
{
    private const uint Width = 1280;
    private const uint Height = 720;
    private const float FixedDeltaTime = 1f / 60f;

    public static void Main(string[] args)
    {
        if (args.Contains("--rehearse"))
        {
            Rehearsal.Verify();
            return;
        }

        if (args.Contains("--aibou-run"))
        {
            throw new NotSupportedException(
                "Lamplighters uses a manual AibouHost frame loop and does not implement GameApplication verify mode.");
        }

        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            throw new PlatformNotSupportedException("Lamplighters currently uses the Windows D3D12 host.");
        }

        RunWindowed(args);
    }

    private static void RunWindowed(string[] args)
    {
        var builder = AibouHostBuilder.Create()
            .UseWindowsPlatform(options =>
            {
                options.Title = "LAMPLIGHTERS  /  THE COURTYARD";
                options.Width = Width;
                options.Height = Height;
                options.Resizable = true;
            })
            .UseD3D12Rhi(options =>
            {
                options.InitialWidth = Width;
                options.InitialHeight = Height;
                if (args.Contains("--software") || args.Contains("--aibou-software"))
                {
                    options.AdapterPreference = RhiAdapterPreference.Software;
                }
            })
            .UseWindowsAudio(48)
            .AddContentSystem(options => options.ContentRoot = AppContext.BaseDirectory)
            .AddStandard3DRenderer(options =>
            {
                options.Width = Width;
                options.Height = Height;
                options.EnableTemporalJitter = false;
                options.EnableSky = false;
                options.EnableProbeGi = false;
                options.EnableSsao = false;
                options.EnableBloom = false;
                options.EnableFxaa = true;
                options.EnableScreenSpaceOutlines = false;
                options.MaxShadowedSpotLights = 0;
            })
            .AddUiOverlay();

        using var host = builder.Build();
        host.Start();
        IAibouServiceProvider services = host.Services;
        IPlatformSubsystem platform = services.GetRequiredService<IPlatformSubsystem>();
        IRhiDevice rhi = services.GetRequiredService<IRhiDevice>();
        RendererSubsystem renderer = services.GetRequiredService<RendererSubsystem>();
        rhi.ConfigureSwapChain(platform.Window.NativeHandle, platform.Window.Width, platform.Window.Height);

        var players = new Players.Players();
        var game = new Courtyard();
        var world = new WorldPresentation(renderer, services.GetRequiredService<ContentManager>(), game);
        var hud = new Hud(services.GetRequiredService<UiOverlayPass>());
        IAudioDevice audioDevice = services.GetRequiredService<IAudioDevice>();
        using var audio = new AudioCues(audioDevice);
        var playedLanterns = new bool[12];
        var listeners = new AudioListener[4];
        Console.WriteLine($"Lamplighters | {rhi.BackendName} on {rhi.Capabilities.AdapterName}");

        var clock = Stopwatch.StartNew();
        double last = 0;
        float accumulator = 0f;
        bool previousGateOpen = game.GateOpen;
        try
        {
            while (!platform.Window.IsClosing)
            {
                double now = clock.Elapsed.TotalSeconds;
                float frameTime = (float)Math.Clamp(now - last, 0d, .1d);
                last = now;
                if (platform.Window.TryConsumeResize(out uint width, out uint height) && width > 0 && height > 0)
                {
                    renderer.Resize(width, height);
                }

                if (!platform.Window.HasFocus)
                {
                    frameTime = 0f;
                }

                if (platform.Input.WasKeyPressed(KeyCode.Escape))
                {
                    break;
                }

                accumulator += frameTime;
                while (accumulator >= FixedDeltaTime)
                {
                    players.Update(platform.Input, FixedDeltaTime);
                    game.Step(FixedDeltaTime, players.Commands, players);
                    PlayNewLanterns(game, audio, playedLanterns);
                    if (!previousGateOpen && game.GateOpen)
                    {
                        audio.PlayGate(new Vector2(0f, 4f));
                    }

                    previousGateOpen = game.GateOpen;
                    accumulator -= FixedDeltaTime;
                }

                LayoutAndListeners.RebuildViews(renderer.ScreenViews, players, game, renderer.Options.Width, renderer.Options.Height);
                int listenerCount = LayoutAndListeners.BuildListeners(listeners, renderer.ScreenViews, players, game);
                audioDevice.SetListeners(listeners.AsSpan(0, listenerCount));

                world.Draw(game, game.ElapsedSeconds);
                hud.Draw(players, game, renderer.ScreenViews, renderer.Options.Width, renderer.Options.Height);
                host.Tick(frameTime);
            }
        }
        finally
        {
            rhi.WaitIdle();
        }
    }

    private static void PlayNewLanterns(Courtyard game, AudioCues audio, bool[] played)
    {
        for (int i = 0; i < game.Lanterns.Length; i++)
        {
            bool lit = game.IsLanternLit(i);
            if (lit && !played[i])
            {
                audio.PlayLantern(game.Lanterns[i]);
            }

            played[i] = lit;
        }
    }
}
