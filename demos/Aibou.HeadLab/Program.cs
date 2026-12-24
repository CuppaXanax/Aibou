using Aibou.Core.Hosting;
using Aibou.GameTest.Rendering;
using Aibou.Platform;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Vulkan;
using Aibou.Samples.Materials;
using Aibou.Shaders;
using static System.MathF;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]

namespace HeadLab;

static class Program
{
    public const int Size = 480;
    enum Framing { Body, Head, Paw, Feet, Tail }
    static readonly (KeyCode Key, uint Bit)[] Layers =
    [
        (KeyCode.G, ClaySurface.Shape), (KeyCode.T, ClaySurface.Tools),
        (KeyCode.P, ClaySurface.Ridges), (KeyCode.N, ClaySurface.Pores),
        (KeyCode.R, ClaySurface.Polish), (KeyCode.C, ClaySurface.Pigment),
        (KeyCode.W, ClaySurface.Wax), (KeyCode.S, ClaySurface.Highlights)
    ];

    static void Main(string[] args)
    {
        string path = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal))
            ?? Path.GetFullPath(@"..\library\models\misc\gromit\source\gromit (1).glb");
        var study = new Study(path);
        if (args.Contains("--measure"))
        {
            return;
        }
        bool capture = args.Contains("--capture");
        var builder = AibouHostBuilder.Create();
        if (!capture)
        {
            builder.UseWindowsPlatform(o =>
            {
                o.Title = "GROMIT LAB   /   Original | Rebuilt | Clay or error (H)   -   F framing   1-4 views   G T P N R C W S layers   A restore";
                o.Width = Size * 3;
                o.Height = Size;
                o.Resizable = false;
            });
        }
        if (args.Contains("--vulkan"))
        {
            builder.UseVulkanRhi(o =>
            {
                o.InitialWidth = Size * 3;
                o.InitialHeight = Size;
            });
        }
        else
        {
            builder.UseD3D12Rhi(o =>
            {
                o.InitialWidth = Size * 3;
                o.InitialHeight = Size;
            });
        }
        using var host = builder.AddRenderGraph(o =>
        {
            o.Width = Size * 3;
            o.Height = Size;
            o.VSync = true;
        }).AddRenderPass(sp => new StudyPass(sp.GetRequiredService<IRhiDevice>(),
            sp.GetRequiredService<IShaderCompiler>(), study))
            .AddRenderPass(sp => new ResolvePass(sp.GetRequiredService<IRhiDevice>(),
                sp.GetRequiredService<IShaderCompiler>())).Build();
        host.Start();
        var device = host.Services.GetRequiredService<IRhiDevice>();
        uint layers = ClaySurface.All;
        try
        {
            if (capture)
            {
                void Save(string name, float yaw, Framing shot, uint mask)
                {
                    SetView(yaw, 0, 1, name == "error", shot, mask);
                    host.Tick(1f / 60);
                    string output = Path.Combine(Path.GetTempPath(), $"HeadLab-{device.BackendName}-{name}.png");
                    if (!GameTestVisualCapture.TryCapturePng(device, output))
                    {
                        throw new InvalidOperationException($"Could not capture {output}");
                    }
                    Console.WriteLine(output);
                }
                foreach (var (name, yaw, shot) in new[]
                {
                    ("front", 0f, Framing.Body), ("quarter", .68f, Framing.Body), ("side", PI / 2, Framing.Body),
                    ("back", PI, Framing.Body), ("error", .68f, Framing.Body), ("head", 0f, Framing.Head),
                    ("paw", -.38f, Framing.Paw), ("feet", .33f, Framing.Feet), ("tail", 2.15f, Framing.Tail)
                })
                {
                    Save(name, yaw, shot, layers);
                }
                if (args.Contains("--layers"))
                {
                    foreach (var (key, bit) in Layers)
                    {
                        Save($"without-{key}", 0, Framing.Head, layers ^ bit);
                    }
                }
                return;
            }
            var platform = host.Services.GetRequiredService<IPlatformSubsystem>();
            device.ConfigureSwapChain(platform.Window.NativeHandle, Size * 3, Size);
            var input = platform.Input;
            float angle = 0, tilt = 0, zoom = 1;
            Framing framing = Framing.Body;
            bool heat = false;
            while (!platform.Window.IsClosing && !input.WasKeyPressed(KeyCode.Escape))
            {
                if (input.WasKeyPressed(KeyCode.H))
                {
                    heat = !heat;
                }
                foreach (var (key, bit) in Layers)
                {
                    if (input.WasKeyPressed(key))
                    {
                        layers ^= bit;
                        Console.WriteLine($"{key}: {((layers & bit) != 0 ? "on" : "off")}");
                    }
                }
                if (input.WasKeyPressed(KeyCode.A))
                {
                    layers = ClaySurface.All;
                    heat = false;
                }
                if (input.WasKeyPressed(KeyCode.F))
                {
                    framing = framing == Framing.Tail ? Framing.Body : framing + 1;
                    angle = framing switch { Framing.Tail => 2.15f, Framing.Paw => -.38f, Framing.Feet => .33f, _ => 0 };
                    tilt = 0;
                    zoom = 1;
                }
                if (input.IsMouseButtonDown(MouseButton.Left))
                {
                    angle += input.MouseDelta.X * .01f;
                    tilt = Math.Clamp(tilt - input.MouseDelta.Y * .01f, -PI / 2, PI / 2);
                }
                zoom = Math.Clamp(zoom * Exp(input.ScrollWheelDelta * .1f), .6f, 3f);
                if (input.WasKeyPressed(KeyCode.D1) || input.WasKeyPressed(KeyCode.D2) ||
                    input.WasKeyPressed(KeyCode.D3) || input.WasKeyPressed(KeyCode.D4))
                {
                    angle = input.WasKeyPressed(KeyCode.D2) ? .68f : input.WasKeyPressed(KeyCode.D3) ? PI / 2 :
                        input.WasKeyPressed(KeyCode.D4) ? PI : 0;
                    tilt = 0;
                    zoom = 1;
                }
                SetView(angle, tilt, zoom, heat, framing, layers);
                host.Tick(1f / 60);
            }
        }
        finally
        {
            device.WaitIdle();
        }
    }

    static void SetView(float yaw, float pitch, float zoom, bool heat, Framing framing, uint layers)
    {
        var (focus, scale) = framing switch
        {
            Framing.Head => (new Float4(0f, 1.132f, .18f, 1f), 3.1f),
            Framing.Paw => (new Float4(.594f, .707f, .117f, 0f), 5.6f),
            Framing.Feet => (new Float4(0f, .132f, .074f, 0f), 3.4f),
            Framing.Tail => (new Float4(0f, .524f, -.205f, 0f), 5.4f),
            _ => (new Float4(0f, .68f, .025f, 0f), 1.32f)
        };
        Studio.C.Focus = focus;
        Studio.C.Camera = new Float4(Cos(yaw), Sin(yaw), pitch, scale * zoom);
        Studio.C.Mode = new Float4(heat ? 2 : 1, 0, layers, 0);
    }
}
