using System.Diagnostics;
using System.Numerics;
using Aibou.Audio.XAudio2;
using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.Drawing.Software;
using Aibou.GameTest;
using Aibou.GameTest.Rendering;
using Aibou.Platform;
using Aibou.Platform.Windows;
using Aibou.Plugin.Jolt;
using Aibou.Rendering;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Aibou.Surfaces;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]

namespace PocketDesk;

internal static class Program
{
    static int Main(string[] args)
    {
        const uint width = 1600, height = 900;
        bool capture = args.Contains("--capture");
        bool benchmark = args.Contains("--benchmark");
        var builder = AibouHostBuilder.Create().UsePlugin<JoltPhysicsPlugin>();
        if ((!capture && !benchmark) || args.Contains("--window"))
        {
            builder.UseWindowsPlatform(o =>
            {
                o.Title = "AIBOU   /   POCKET DESK      1-3  Cartridge      E  Cycle      TAB  Play view      P  Palette";
                o.Width = width;
                o.Height = height;
                o.Resizable = true;
            });
        }
        if (args.Contains("--vulkan"))
        {
            builder.UseVulkanRHI(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
            });
        }
        else
        {
            builder.UseD3D12RHI(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
                if (args.Contains("--software"))
                {
                    o.AdapterPreference = RHIAdapterPreference.Software;
                }
            });
        }
        using var host = builder.UseSoftwareDrawing().UseXAudio2().AddContentSystem()
            .AddContentProvider(_ => new FileSystemContentProvider(Path.Combine(AppContext.BaseDirectory, "Content")))
            .AddSingleton(sp => new GameBoyCartridgeImporter(sp.GetRequiredService<IDrawingSurfaceFactory>()))
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.EnableTemporalJitter = false;
                o.VSync = !benchmark;
                o.EnableProbeGi = false;
                o.EnableBloom = true;
                o.EnableFxaa = false;
                o.EnableSsao = true;
                o.ShadowMapSize = 2048;
                o.ShadowDistance = 64;
                o.MaxShadowedSpotLights = 0;
                o.EnableRayTracedShadows = args.Contains("--rt");
                o.EnableRayTracedReflections = args.Contains("--rt");
            }).Build();
        host.Start();
        var services = host.Services;
        var device = services.GetRequiredService<IRHIDevice>();
        Console.WriteLine($"{device.BackendName}: {device.Capabilities.AdapterName}");
        var importer = services.GetRequiredService<GameBoyCartridgeImporter>();
        var provider = services.GetRequiredService<IContentProvider>();
        Cartridge Load(string uri) => importer.LoadAsync(provider, uri).GetAwaiter().GetResult();
        var carts = new List<Cartridge>
        {
            Load("Cartridges/MoonHaul.gb"),
            Load("Cartridges/TideRun.gbc")
        };
        if (args.FirstOrDefault(a => a.EndsWith(".gb", StringComparison.OrdinalIgnoreCase) ||
            a.EndsWith(".gbc", StringComparison.OrdinalIgnoreCase)) is string file)
        {
            try
            {
                var cart = Load(Path.GetFullPath(file));
                using var probe = new Dmg(cart.Rom);
                carts.Add(cart);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException
                or ArgumentException or NotSupportedException or InvalidOperationException)
            {
                Console.Error.WriteLine($"Cannot load {Path.GetFileName(file)}: {e.Message}");
                return 1;
            }
        }
        for (int i = 0; i < carts.Count; i++)
        {
            Console.WriteLine($"{i + 1}: {carts[i].Title} (type {carts[i].Type:X2})");
        }
        using var desk = new PocketDesk(services, [.. carts], args.Contains("--purple"),
            starts => new JoltCartPhysics(services, starts));
        try
        {
            if (benchmark)
            {
                Benchmark(host, device, desk, carts[0]);
                return 0;
            }
            if (capture)
            {
                Capture(host, device, desk, carts.Count);
                return 0;
            }
            var platform = services.GetRequiredService<IPlatformSubsystem>();
            IDropTargetHost? dropHost = platform.Window as IDropTargetHost;
            using var dropTarget = new CartridgeDropTarget(
                importer,
                desk.QueueCartridge,
                desk.SetDropHover);
            if (dropHost is not null)
            {
                dropHost.DropTarget = dropTarget;
            }
            var clock = Stopwatch.StartNew();
            try
            {
                while (!platform.Window.IsClosing && !platform.Input.WasKeyPressed(KeyCode.Escape))
                {
                    float dt = Math.Clamp((float)clock.Elapsed.TotalSeconds, .00001f, .1f);
                    clock.Restart();
                    desk.Tick(platform.Input, dt);
                    desk.Present();
                    host.Tick(dt);
                }
            }
            finally
            {
                if (dropHost?.DropTarget == dropTarget)
                {
                    dropHost.DropTarget = null;
                }
            }
            return 0;
        }
        finally
        {
            device.WaitIdle();
        }
    }

    static void Benchmark(IAibouHost host, IRHIDevice device, PocketDesk desk, Cartridge cartridge)
    {
        using var emulator = new Dmg(cartridge.Rom);
        const int frames = 180;
        for (int i = 0; i < 60; i++)
        {
            emulator.Frame(0);
        }
        var timer = Stopwatch.StartNew();
        for (int i = 0; i < frames; i++)
        {
            emulator.Frame(0);
        }
        Console.WriteLine($"DMG only: {timer.Elapsed.TotalMilliseconds / frames:F2} ms/frame");

        var context = new GameTestContext("PocketDesk throughput", 70224f / 4194304);
        context.OnTick += dt => desk.Tick(context.RawInput, dt);
        context.PressKey(KeyCode.D1);
        context.AdvanceTicks(100);
        for (int i = -20; i < frames; i++)
        {
            if (i == 0)
            {
                device.WaitIdle();
                timer.Restart();
            }
            context.AdvanceTicks(1);
            desk.Present();
            host.Tick(context.FixedDeltaTime);
        }
        device.WaitIdle();
        double ms = timer.Elapsed.TotalMilliseconds / frames;
        Console.WriteLine($"Full desk, including DMG: {ms:F2} ms/frame ({1000/ms:F1} fps, VSync off)");
    }

    static void Capture(IAibouHost host, IRHIDevice device, PocketDesk desk, int count)
    {
        var context = new GameTestContext("PocketDesk");
        context.OnTick += dt => desk.Tick(context.RawInput, dt);
        var folder = Path.Combine("artifacts", "PocketDesk", device.BackendName);
        Directory.CreateDirectory(folder);
        GameTestFrameCapture Shot(string name)
        {
            desk.Present();
            host.Tick(context.FixedDeltaTime);
            host.Tick(context.FixedDeltaTime);
            string path = Path.Combine(folder, name + ".png");
            if (!GameTestVisualCapture.TryCapturePng(device, path) ||
                !GameTestVisualCapture.TryCaptureBackBuffer(device, out var frame) || frame == null)
            {
                throw new GameTestFailureException($"Capture failed: {path}");
            }
            GameTestVisualCapture.AssertFrameNotBlank(frame, 64, name);
            Console.WriteLine(path);
            return frame;
        }

        context.AdvanceTicks(60);
        var off = Shot("desk");
        var camera = host.Services.GetRequiredService<RendererSubsystem>().Scene.Camera;
        void PointAt(Vector3 location, byte expected)
        {
            var clip = Vector4.Transform(new Vector4(location, 1), camera.UnjitteredViewProjectionMatrix);
            context.RawInput.SetMousePosition(new((1 + clip.X / clip.W) * off.Width / 2,
                (1 - clip.Y / clip.W) * off.Height / 2));
            context.AdvanceTicks(2);
            if (desk.Buttons != expected)
            {
                throw new GameTestFailureException($"Expected button mask {expected}, got {desk.Buttons}.");
            }
        }
        context.RawInput.SetMouseButton(MouseButton.Left, down: true);
        PointAt(new(-3.47f, 3.61f, 2.27f), 2);
        PointAt(new(-2.42f, 3.61f, 1.19f), 4);
        PointAt(new(3.04f, 3.61f, 2.01f), 16);
        PointAt(new(1.35f, 3.61f, 2.92f), 32);
        PointAt(new(-1.01f, 3.45f, 5.06f), 64);
        PointAt(new(.60f, 3.45f, 5.06f), 128);
        context.RawInput.SetMouseButton(MouseButton.Left, down: false);
        PointAt(new(.60f, 3.45f, 5.06f), 0);
        context.RawInput.SetMousePosition(new(off.Width * .68f, off.Height * .29f));
        context.RawInput.SetMouseButton(MouseButton.Left, down: true);
        context.AdvanceTicks(1);
        context.RawInput.SetMouseButton(MouseButton.Left, down: false);
        context.AdvanceTicks(51);
        Shot("slot");
        context.AdvanceTicks(61);
        if (desk.Active != 0 || !desk.Pixels.ContainsAnyExcept(desk.Pixels[0]))
        {
            throw new GameTestFailureException("Clicking the first cartridge did not boot Moon Haul.");
        }
        context.RawInput.SetGamepad(0, new GamepadState(true, default, default, 0, 0, GamepadButtons.DPadRight | GamepadButtons.A));
        context.AdvanceTicks(7);
        var on = Shot("powered");
        context.RawInput.SetGamepad(0, default);
        GameTestVisualCapture.AssertVisualChange(off, on);
        void ClickPower(float x)
        {
            context.RawInput.SetMouseButton(MouseButton.Left, down: true);
            PointAt(new(x, 3.43f, -7.08f), 0);
            context.RawInput.SetMouseButton(MouseButton.Left, down: false);
            context.AdvanceTicks(28);
        }
        ClickPower(-1.93f);
        if (desk.Active != -1 || desk.IsTrayEmpty || !desk.Pixels.IsEmpty)
        {
            throw new GameTestFailureException("Power off must stop the emulator without ejecting the cartridge.");
        }
        GameTestVisualCapture.AssertVisualChange(on, Shot("switched-off"), .25f);
        ClickPower(-2.48f);
        if (desk.Active != 0 || !desk.Pixels.ContainsAnyExcept(desk.Pixels[0]))
        {
            throw new GameTestFailureException("Power on did not restart the seated cartridge.");
        }
        context.PressKey(KeyCode.Tab);
        context.AdvanceTicks(52);
        var screen = Shot("lcd");
        context.PressKey(KeyCode.P);
        context.AdvanceTicks(3);
        var pocket = Shot("pocket");
        GameTestVisualCapture.AssertVisualChange(screen, pocket);
        context.PressKey(KeyCode.P);
        context.AdvanceTicks(3);
        GameTestVisualCapture.AssertVisualChange(pocket, Shot("backlit"));
        for (int i = 1; i < count; i++)
        {
            context.PressKey(i == 1 ? KeyCode.E : KeyCode.D3);
            context.AdvanceTicks(36);
            if (desk.Active != -1 || desk.IsTrayEmpty)
            {
                throw new GameTestFailureException("Power remained on during ejection.");
            }
            Shot($"eject-{i}");
            context.AdvanceTicks(171);
            if (desk.Active != i || (i == 1 && desk.ColorPixels.ToArray().Distinct().Count() <= 4))
            {
                throw new GameTestFailureException("Cartridge swap did not boot.");
            }
            Shot($"game-{i + 1}");
        }
        context.PressKey(count == 2 ? KeyCode.D2 : KeyCode.D3);
        context.AdvanceTicks(110);
        if (!desk.IsTrayEmpty)
        {
            throw new GameTestFailureException("Reselecting the active cartridge did not eject it.");
        }
    }
}
