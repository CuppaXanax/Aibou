using System.Diagnostics;
using System.Numerics;
#if AIBOU_PACKAGED
using Aibou.Content;
using Aibou.Content.Compression;
using Aibou.Content.Pak;
#endif
using Aibou.Audio;
using Aibou.Audio.XAudio2;
using Aibou.Core.Hosting;
using Aibou.Drawing.Software;
using Aibou.GameTest;
using Aibou.GameTest.Rendering;
using Aibou.Platform;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Vulkan;
using Aibou.Surfaces;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]

namespace ClayFace;

static partial class Program
{
    static partial void ReportCapture(IAibouHost host, int facePipelines);

    public const int Width = 1280, Height = 720;

    static void Main(string[] args)
    {
        bool capture = args.Contains("--capture");
        var builder = AibouHostBuilder.Create();
#if AIBOU_PACKAGED
        string packageDirectory = Path.Combine(AppContext.BaseDirectory, "Content");
        if (!File.Exists(Path.Combine(packageDirectory, "manifest.json")))
        {
            throw new InvalidDataException("Packaged game is missing Content\\manifest.json.");
        }
        builder
            .AddContentSystem(o => o.ContentRoot = packageDirectory)
            .AddContentProvider(_ => new MultiPakContentProvider(packageDirectory, PakCompressionCodecs.CreateRegistry()));
#endif
        if (!capture)
        {
            builder.UseWindowsPlatform(o =>
            {
                o.Title = "ClayFace  /  Sprout!";
                o.Width = Width;
                o.Height = Height;
                o.Resizable = false;
            });
        }
        if (args.Contains("--vulkan"))
        {
            builder.UseVulkanRhi(o =>
            {
                o.InitialWidth = Width;
                o.InitialHeight = Height;
            });
        }
        else
        {
            builder.UseD3D12Rhi(o =>
            {
                o.InitialWidth = Width;
                o.InitialHeight = Height;
            });
        }
#if AIBOU_PACKAGED
        builder.UsePackagedShaderArchive();
#endif
        int facePipelines = 0;
        using var host = builder.UseSoftwareDrawing().UseXAudio2()
            .AddRenderGraph(o =>
            {
                o.Width = Width;
                o.Height = Height;
                o.VSync = true;
            })
            .AddRenderPass(sp =>
            {
                var pass = new FacePass(sp.GetRequiredService<IRhiDevice>(), sp.GetRequiredService<IShaderCompiler>());
                facePipelines++;
                return pass;
            })
            .AddUiOverlay().Build();
        host.Start();
        var services = host.Services;
        var device = services.GetRequiredService<IRhiDevice>();
        var platform = services.GetService<IPlatformSubsystem>();
        if (platform != null)
        {
            device.ConfigureSwapChain(platform.Window.NativeHandle, Width, Height);
            platform.Window.CursorMode = CursorMode.Hidden;
        }
        using var hud = new Hud(services.GetRequiredService<UiOverlayPass>(), device, services.GetRequiredService<IDrawingSurfaceFactory>());
        var toy = new Toy(new Sounds(services.GetRequiredService<IAudioDevice>()), args.Contains("--clay"))
        {
            Lab = args.Contains("--lab")
        };
        try
        {
            if (capture)
            {
                Capture(host, device, hud, toy);
                ReportCapture(host, facePipelines);
                return;
            }
            var timer = Stopwatch.StartNew();
            float elapsed = 0;
            int frames = 0, fps = 0;
            long bytes = 0;
            while (!platform!.Window.IsClosing && !platform.Input.WasKeyPressed(KeyCode.Escape))
            {
                float dt = (float)timer.Elapsed.TotalSeconds;
                timer.Restart();
                elapsed += dt;
                frames++;
                if (elapsed >= .5f)
                {
                    fps = (int)MathF.Round(frames / elapsed);
                    frames = 0;
                    elapsed = 0;
                }
                long before = GC.GetAllocatedBytesForCurrentThread();
                toy.Update(platform.Input, Math.Clamp(dt, .00001f, .05f));
                hud.Draw(toy, platform.Input.MousePosition, fps, bytes);
                bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                host.Tick(dt);
            }
        }
        finally
        {
            device.WaitIdle();
        }
    }

    static void Capture(IAibouHost host, IRhiDevice device, Hud hud, Toy toy)
    {
        var test = new GameTestContext("ClayFace");
        var input = test.RawInput;
        test.OnTick += dt => toy.Update(input, dt);
        void Shot(string name)
        {
            long bytes = 0, hostBytes = 0;
            for (int i = 0; i < 5; i++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                toy.Update(input, test.FixedDeltaTime);
                hud.Draw(toy, input.MousePosition, (int)MathF.Round(1 / test.FixedDeltaTime), bytes);
                bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                before = GC.GetAllocatedBytesForCurrentThread();
                host.Tick(test.FixedDeltaTime);
                hostBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            }
            string path = Path.Combine(Path.GetTempPath(), $"ClayFace-{device.BackendName}-{name}.png");
            if (!GameTestVisualCapture.TryCapturePng(device, path))
            {
                throw new GameTestFailureException($"Capture failed: {path}");
            }
            Console.WriteLine($"{path} (toy + HUD {bytes} B/frame, host tick {hostBytes} B/frame)");
        }
        void Pin(Vector2 from, Vector2 to, bool shift, int material)
        {
            Vector2 xy = (from - new Vector2(Width, Height) * .5f) * (3.2f / Height);
            var hit = Face.Trace(new(xy.X, -xy.Y, 4.5f), new(0, 0, -1));
            if (hit.y != material)
            {
                throw new GameTestFailureException($"Expected material {material} at {from}, got {hit.y}");
            }
            input.SetMousePosition(from);
            input.SetMouseButton(MouseButton.Left, true);
            test.AdvanceTicks(1);
            if (!toy.Holding)
            {
                throw new GameTestFailureException($"Missed grab at {from}");
            }
            input.SetMousePosition(to);
            test.AdvanceTicks(24);
            input.SetMouseButton(MouseButton.Right, !shift);
            input.SetKey(KeyCode.Shift, shift);
            input.SetMouseButton(MouseButton.Left, false);
            test.AdvanceTicks(1);
            input.SetMouseButton(MouseButton.Right, false);
            input.SetKey(KeyCode.Shift, false);
        }
        if (toy.Lab)
        {
            test.PressKey(KeyCode.F);
            int frame = toy.LabFrame;
            void Compare(KeyCode key, int style, string name)
            {
                test.PressKey(key);
                test.AdvanceTicks(2);
                if (!toy.LabPaused || toy.LabFrame != frame || toy.LabStyle != style)
                {
                    throw new GameTestFailureException($"Lab did not select {name} at frame {frame}");
                }
                Shot(name);
            }
            Compare(KeyCode.A, 1, "procedural");
            Compare(KeyCode.B, 2, "texture");
            Compare(KeyCode.C, 3, "hybrid");
            test.PressKey(Toy.Period);
            test.AdvanceTicks(2);
            if (!toy.LabPaused || toy.LabFrame != frame + 1)
            {
                throw new GameTestFailureException("Lab freeze/step failed");
            }
            input.SetMouseButton(MouseButton.Left, true);
            input.SetMouseDelta(new(60, 40));
            input.SetScrollDelta(2);
            test.AdvanceTicks(1);
            input.SetMouseButton(MouseButton.Left, false);
            test.AdvanceTicks(1);
            input.SetKey(KeyCode.Shift, true);
            input.SetMouseButton(MouseButton.Left, true);
            input.SetMouseDelta(new(30, 20));
            test.AdvanceTicks(1);
            input.SetMouseButton(MouseButton.Left, false);
            input.SetKey(KeyCode.Shift, false);
            if (Face.C.View.y == 0 || Face.C.Studio.x == 0 || toy.LabZoom <= 1 || Face.C.Lab.z == 0 || Face.C.Lab.w == 0)
            {
                throw new GameTestFailureException("Lab orbit, zoom or light drag failed");
            }
            for (int i = 0; i < 5; i++)
            {
                test.PressKey((KeyCode)((int)KeyCode.D1 + i));
                test.AdvanceTicks(2);
            }
            test.PressKey(KeyCode.L);
            test.AdvanceTicks(2);
            if (toy.LabFeatures != 0 || toy.Lab || Face.C.Lab.x != 0 || Face.C.View.y != 0)
            {
                throw new GameTestFailureException("Lab layers or return to Sprout failed");
            }
            return;
        }
        input.SetMousePosition(new(982, 326));
        test.AdvanceTicks(18);
        bool clay = toy.Mode == 1;
        Shot(clay ? "clay-rest" : "rest");
        Pin(new(640, 389), new(1060, 492), false, 10);
        Pin(new(390, 364), new(133, 227), true, 4);
        test.AdvanceTicks(10);
        if (toy.Pinned != 2)
        {
            throw new GameTestFailureException("Pin count mismatch");
        }
        Shot(clay ? "clay-pins" : "pins");
        if (clay)
        {
            return;
        }
        test.PressKey(KeyCode.R);
        test.PressKey(KeyCode.Tab);
        test.PressKey(KeyCode.F);
        test.AdvanceTicks(145);
        if (toy.Pinned != 0 || toy.Mode != 1 || !toy.StopMotion)
        {
            throw new GameTestFailureException("Reset or clay toggle failed");
        }
        Shot("clay");
        test.PressKey(KeyCode.Tab);
        test.PressKey(KeyCode.F);
        test.AdvanceTicks(6);
        if (toy.Mode != 2 || toy.StopMotion)
        {
            throw new GameTestFailureException("Jelly toggle failed");
        }
        Shot("jelly");
    }
}
