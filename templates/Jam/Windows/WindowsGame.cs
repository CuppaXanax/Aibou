using System.Diagnostics;
using Aibou.Audio.Windows;
using Aibou.Content;
using Aibou.Content.Compression;
using Aibou.Content.Pak;
using Aibou.Core.Hosting;
using Aibou.GameApplication;
#if DEBUG && !AIBOU_PACKAGED
using Aibou.Development;
#endif
using Aibou.Platform;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]

namespace Jam;

public static class WindowsGame
{
    public static void Run(GameApplicationBuilder app, Game game)
    {
        var args = app.Args;
        var builder = app.HostBuilder;
        var settings = app.GetConfigurationSnapshot();
        string contentRoot = Path.Combine(AppContext.BaseDirectory, "Content");
        string prefix = "";
#if DEBUG && !AIBOU_PACKAGED
        contentRoot = SourceContentRoot();
        builder.AddDevelopmentHotReload(o => o.OnReloadError = Console.Error.WriteLine);
#elif AIBOU_PACKAGED
        prefix = "pak://";
#endif
        builder.AddContentSystem(o => o.ContentRoot = contentRoot);
        string packageDirectory = Path.Combine(AppContext.BaseDirectory, "Content");
        using MultiPakContentProvider? packages = File.Exists(Path.Combine(packageDirectory, "manifest.json"))
            ? new MultiPakContentProvider(packageDirectory, PakCompressionCodecs.CreateRegistry())
            : null;
        if (packages is not null)
        {
            builder.AddContentProvider(_ => packages);
        }

        if (args.Contains("--headless"))
        {
            builder.UseFrameMiddleware(sp => new GameLoop(game, sp));
            using var headless = app.Build();
            headless.Start();
            game.LoadContentAsync(headless.Host.Services.GetRequiredService<IContentManager>(), prefix).GetAwaiter().GetResult();
            headless.RunFrames(1);
            Console.WriteLine($"{settings.Name}: frame {headless.Host.FrameCount}");
            return;
        }

        bool smoke = args.Contains("--smoke");
        ShaderVariantArchive? shaders = null;
#if AIBOU_PACKAGED
        if (packages is null)
        {
            throw new InvalidDataException("Packaged game is missing Content\\manifest.json.");
        }
        shaders = ShaderVariantArchive.Open("dxil", ReadAsset(packages, "pak://Shaders/shaders.bin"));
#endif
        if (!smoke)
        {
            builder.UseWindowsPlatform(o =>
            {
                o.Title = settings.Name;
                o.Width = 1280;
                o.Height = 720;
            });
        }

        builder
            .UseD3D12Rhi(o =>
            {
                o.ShaderCompiler = shaders;
                if (args.Contains("--software"))
                {
                    o.AdapterPreference = RhiAdapterPreference.Software;
                }
            })
            .UseWindowsAudio()
            .AddRenderGraph(o =>
            {
                o.ClearColor = Game.CornflowerBlue;
                o.UseDefault3DPasses = false;
            })
            .AddUiOverlay()
            .UseFrameMiddleware(sp => new GameLoop(game, sp));
        using var application = app.Build();
        application.Start();
        var host = application.Host;
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var ui = host.Services.GetRequiredService<UiOverlayPass>();
        var loop = host.Services.GetRequiredService<GameLoop>();
        game.LoadContentAsync(host.Services.GetRequiredService<IContentManager>(), prefix).GetAwaiter().GetResult();
        ui.Warmup(renderer);
        var platform = host.Services.GetService<IPlatformSubsystem>();
        if (platform != null)
        {
            rhi.ConfigureSwapChain(platform.Window.NativeHandle, platform.Window.Width, platform.Window.Height);
        }

        var clock = Stopwatch.StartNew();
        try
        {
            for (int frame = 0; smoke ? frame < 3 : !platform!.Window.IsClosing; frame++)
            {
                if (platform != null && platform.Window.TryConsumeResize(out uint w, out uint h) && w > 0 && h > 0)
                {
                    renderer.Resize(w, h);
                }

                var input = platform?.Window.HasFocus == true ? platform.Input : null;
                var pad = input?.GetGamepad() ?? default;
                if (input?.WasKeyPressed(KeyCode.Escape) == true || pad.IsPressed(GamepadButtons.Back))
                {
                    break;
                }

                float move = MathF.Abs(pad.LeftStick.X) > .15f ? pad.LeftStick.X : 0;
                if (input is not null)
                {
                    if (input.IsKeyDown(KeyCode.A) || input.IsKeyDown(KeyCode.Left))
                    {
                        move--;
                    }
                    if (input.IsKeyDown(KeyCode.D) || input.IsKeyDown(KeyCode.Right))
                    {
                        move++;
                    }
                    if (input.IsMouseButtonDown(MouseButton.Left))
                    {
                        move = input.MousePosition.X < renderer.Options.Width / 2f ? -1 : 1;
                    }
                }
                bool pressed = smoke ? frame == 1 : pad.IsPressed(GamepadButtons.A) ||
                    input?.IsKeyDown(KeyCode.Space) == true || input?.IsMouseButtonDown(MouseButton.Left) == true;
                loop.SetInput(move, pressed);
                double dt = smoke ? settings.FixedDeltaTimeSeconds : clock.Elapsed.TotalSeconds;
                clock.Restart();
                host.Tick(dt);
            }
            if (smoke)
            {
                rhi.WaitIdle();
                byte[] pixels = new byte[renderer.Options.Width * renderer.Options.Height * 4];
                if (!rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), pixels, out _, out _) ||
                    ui.QuadsDrawnLastFrame == 0 || ui.DroppedQuadsLastFrame != 0)
                {
                    throw new InvalidOperationException("Starter HUD did not render.");
                }

                string firstPixel = Convert.ToHexString(pixels.AsSpan(0, 4));
                string? expectedPixel = Environment.GetEnvironmentVariable("AIBOU_SMOKE_EXPECT_PIXEL");
                if (expectedPixel is not null)
                {
                    if (expectedPixel.Length != 8 || expectedPixel.Any(static value => !Uri.IsHexDigit(value)))
                    {
                        throw new InvalidOperationException(
                            "AIBOU_SMOKE_EXPECT_PIXEL must contain exactly 8 hexadecimal RGBA digits.");
                    }

                    if (!string.Equals(firstPixel, expectedPixel, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException(
                            $"Starter smoke pixel mismatch: expected RGBA {expectedPixel.ToUpperInvariant()}, actual {firstPixel}.");
                    }
                }
                Console.WriteLine($"Smoke passed. First pixel: {firstPixel}");
            }
        }
        finally
        {
            rhi.WaitIdle();
        }
    }

#if AIBOU_PACKAGED
    private static byte[] ReadAsset(IContentProvider provider, string uri)
    {
        using Stream source = provider.OpenReadAsync(uri).GetAwaiter().GetResult();
        using var buffer = new MemoryStream();
        source.CopyTo(buffer);
        return buffer.ToArray();
    }
#endif

#if DEBUG && !AIBOU_PACKAGED
    private static string SourceContentRoot([System.Runtime.CompilerServices.CallerFilePath] string source = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "..", "Content"));
#endif
}
