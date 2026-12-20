using System.Diagnostics;
using Aibou.Core.Deformation;
using Aibou.Audio;
using Aibou.Audio.Windows;
using Aibou.Content;
using Aibou.Core.Hosting;
#if DEBUG && !AIBOU_PACKAGED
using Aibou.Development;
#endif
using Aibou.Drawing.Software;
using Aibou.Physics;
using Aibou.Platform;
using Aibou.Platform.Windows;
using Aibou.Plugin.Jolt;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Shaders.Graph;
using Aibou.Surfaces;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]

namespace Aibou.Playground;

static class Program
{
    static void Main(string[] args)
    {
        var builder = AibouHostBuilder.Create().UsePlugin<JoltPhysicsPlugin>();
#if DEBUG && !AIBOU_PACKAGED
        builder.AddDevelopmentHotReload(o => o.OnReloadError = Console.Error.WriteLine);
#endif
        if (args.Contains("--rehearse"))
        {
            using var headless = builder.Build();
            headless.Start();
            new Playground(headless.Services.GetRequiredService<IPhysicsWorld3D>()).Rehearse();
            return;
        }
        bool smoke = args.Contains("--smoke");
        bool windowed = !smoke || args.Contains("--window");
        const uint width = 1280, height = 720;
        if (windowed)
        {
            builder.UseWindowsPlatform(o =>
        {
            o.Title = "AIBOU PLAYGROUND    /    Aoba Court     •     Q  Spawn Menu";
            o.Width = width;
            o.Height = height;
            o.Resizable = true;
        });
        }

        var options = new RendererOptions
        {
            Width = width,
            Height = height,
            EnableTemporalJitter = false,
            EnableSky = true,
            EnableSsao = true,
            EnableBloom = true,
            EnableFxaa = true,
            EnableProbeGi = false,
            EnableScreenSpaceOutlines = true,
            MaxShadowedSpotLights = 0,
            ShadowMapSize = 1536,
            ShadowDistance = 64
        };
        var avatars = new Avatars();
        using var host = builder.UseD3D12Rhi(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
                if (args.Contains("--software"))
                {
                    o.AdapterPreference = RhiAdapterPreference.Software;
                }
            })
            .UseWindowsAudio(48)
            .UseSoftwareDrawing()
            .AddContentSystem(o => o.ContentRoot = Avatars.AssetRoot)
            .AddSingleton<IDeformationProvider>(avatars)
            .AddSingleton(options)
            .AddSingleton(sp => new Presentation(sp.GetRequiredService<IRhiDevice>()))
            .AddSubsystem(sp => new RendererSubsystem(options, sp.GetRequiredService<Presentation>(),
                sp.GetService<IShaderCompiler>(), sp.GetService<IContentManager>(), sp.GetService<IDeformationProvider>(),
                graphEmitter: sp.GetService<IShaderGraphEmitter>()))
            .AddUiOverlay().Build();
        host.Start();
        var services = host.Services;
        var rhi = services.GetRequiredService<IRhiDevice>();
        var renderer = services.GetRequiredService<RendererSubsystem>();
        var presentation = services.GetRequiredService<Presentation>();
        var platform = services.GetService<IPlatformSubsystem>();
        if (platform != null)
        {
            rhi.ConfigureSwapChain(platform.Window.NativeHandle, platform.Window.Width, platform.Window.Height);
        }

        var game = new Playground(services.GetRequiredService<IPhysicsWorld3D>());
        var audio = new Audio(services.GetRequiredService<IAudioDevice>(), smoke);
        game.Play = audio.Play;
        var stage = new Stage(game, renderer, services.GetRequiredService<ContentManager>(), avatars);
        var ui = services.GetRequiredService<UiOverlayPass>();
        using var hud = new Hud(ui, rhi, services.GetRequiredService<IDrawingSurfaceFactory>());
        var controls = new Controls();
        Console.WriteLine($"Aoba Court | {rhi.BackendName}: {rhi.Capabilities.AdapterName} | " +
            $"Audio endpoint: {services.GetRequiredService<XAudio2AudioDevice>().HasAudioEndpoint}");

        void Frame(float dt, bool overview = false)
        {
            audio.Update(game);
            stage.Draw(overview);
            hud.Draw(game, controls, presentation.VSync, renderer.Options.Width, renderer.Options.Height, overview);
            host.Tick(dt);
        }
        try
        {
            if (smoke)
            {
                void Shot(string label, bool overview = false)
                {
                    Frame(1f / 60, overview);
                    Frame(1f / 60, overview);
                    if (renderer.DrawCallsLastFrame == 0 || renderer.DrawsDroppedLastFrame != 0 ||
                        renderer.SkinnedDrawsDroppedLastFrame != 0 || ui.QuadsDrawnLastFrame == 0)
                    {
                        throw new InvalidOperationException("Stage or overlay submission failed.");
                    }

                    Console.WriteLine($"{label}: {renderer.DrawCallsLastFrame} draws, {ui.QuadsDrawnLastFrame} UI quads");
                    if (windowed)
                    {
                        return;
                    }

                    rhi.WaitIdle();
                    byte[] pixels = new byte[width * height * 4];
                    if (!rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), pixels, out uint w, out uint h)
                        || w != width || h != height)
                    {
                        throw new InvalidOperationException("D3D12 readback failed.");
                    }

                    Snapshot.Check(label, pixels, (int)width, (int)height, args.Contains("--capture"));
                }
                game.Camera(new(-17, 22.6f, -11), new(-12, 18.8f, -19));
                Shot("roof", true);
                game.ShowPortals();
                Shot("portal");
                var straddling = game.ShowStraddle();
                Shot("straddle");
                game.Remove(straddling);
                game.Blue = game.Orange = null;
                game.Equip(Tool.Phys);
                // 36 cm from the panel: its cyan edge and the open court frame the depth test.
                game.Camera(new(-6.48f, 1.6f, -3.28f), new(-6.48f, 1.6f, -4));
                Shot("wall");
                game.ShowAvatars();
                Shot("rigs");
                int expected = Enum.GetValues<Avatar>().Count(Avatars.Available);
                if (avatars.Count != expected || renderer.UniqueSkinnedPalettesLastFrame < expected)
                {
                    throw new InvalidOperationException($"Expected {expected} avatars, got {avatars.Count} rigs and " +
                        $"{renderer.UniqueSkinnedPalettesLastFrame} skinned palettes.");
                }

                Console.WriteLine($"{avatars.Count} VRM ragdolls, {renderer.UniqueSkinnedPalettesLastFrame} active skin palettes");
                game.Menu = true;
                controls.Choice = 7;
                Shot("catalog");
                if (windowed)
                {
                    renderer.Resize(1024, 768);
                    presentation.VSync = true;
                    Shot("resize-sync");
                    renderer.Resize(width, height);
                    presentation.VSync = false;
                    Shot("restore-free");
                }
                Console.WriteLine($"D3D12 {(windowed ? "swapchain" : "readback")} smoke passed.");
                return;
            }
            var clock = Stopwatch.StartNew();
            double last = 0;
            while (!platform!.Window.IsClosing)
            {
                double now = clock.Elapsed.TotalSeconds;
                float dt = (float)Math.Clamp(now - last, .0001, .05);
                last = now;
                if (platform.Window.TryConsumeResize(out uint w, out uint h) && w > 0 && h > 0)
                {
                    renderer.Resize(w, h); // Renderer also calls IRhiDevice.ResizeSwapChain, once.
                }

                if (platform.Input.WasKeyPressed(KeyCode.F4) && platform.Window.HasFocus)
                {
                    presentation.VSync = !presentation.VSync;
                }

                if (!controls.Read(platform, game, dt))
                {
                    break;
                }

                Frame(dt);
            }
        }
        finally
        {
            if (platform != null)
            {
                platform.Window.CursorMode = CursorMode.Normal;
            }

            rhi.WaitIdle();
        }
    }
}
