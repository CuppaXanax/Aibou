using System.Numerics;
using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.GameTest.Rendering;
using Aibou.Platform;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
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
    const uint BeautyWidth = 1600;
    const uint BeautyHeight = 2000;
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
        string? outputPath = Option(args, "--output");
        string path = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal) && a != outputPath)
            ?? Path.GetFullPath(@"..\library\models\misc\gromit\source\gromit (1).glb");
        var study = new Study(path);
        if (args.Contains("--measure"))
        {
            return;
        }
        bool beauty = args.Contains("--studio");
        if ((beauty || args.Contains("--beauty")) && args.Contains("--compare"))
        {
            throw new ArgumentException("Portrait output cannot be combined with --compare.");
        }
        if ((beauty || args.Contains("--beauty")) && string.IsNullOrWhiteSpace(outputPath))
        {
            throw new ArgumentException("Portrait output requires --output <still.png>.");
        }
        if (args.Contains("--beauty"))
        {
            Portrait.Render(study, Path.GetFullPath(outputPath!), args.Contains("--draft"), args.Contains("--convergence"));
            return;
        }
        bool capture = args.Contains("--capture") || beauty;
        bool compare = args.Contains("--compare");
        const string controls = "F framing   1-4 views   G T P N R C W S layers   A restore";
        uint height = beauty ? BeautyHeight : Size;
        uint width = compare ? Size * 3u : beauty ? BeautyWidth : Size;
        var builder = AibouHostBuilder.Create();
        if (!capture)
        {
            builder.UseWindowsPlatform(o =>
            {
                o.Title = (compare ? "Original | Rebuilt | Clay or error (H)   -   " : "Clay   -   ") + controls;
                o.Width = width;
                o.Height = height;
                o.Resizable = false;
            });
        }
        if (args.Contains("--vulkan"))
        {
            builder.UseVulkanRhi(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
            });
        }
        else
        {
            builder.UseD3D12Rhi(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
            });
        }
        if (compare)
        {
            builder.AddRenderGraph(o =>
            {
                o.Width = width;
                o.Height = height;
                o.VSync = true;
            }).AddRenderPass(sp => new StudyPass(sp.GetRequiredService<IRhiDevice>(),
                sp.GetRequiredService<IShaderCompiler>(), study))
                .AddRenderPass(sp => new ResolvePass(sp.GetRequiredService<IRhiDevice>(),
                    sp.GetRequiredService<IShaderCompiler>()));
        }
        else
        {
            builder.AddContentSystem().AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.EnableSky = beauty;
                o.EnableProbeGi = false;
                o.EnableTaa = true;
                o.TaaHistoryWeight = beauty ? .93f : .9f;
                o.TaaSharpening = beauty ? .12f : 0;
                o.EnableBloom = beauty;
                o.ShadowMapSize = beauty ? 2048u : 1024u;
                // Linear values for the comparison panel's slate background after ACES.
                o.ClearColor = new(.05383f, .07601f, .08518f);
                o.ShadowDistance = Distance + 2;
            });
        }
        using var host = builder.Build();
        host.Start();
        var device = host.Services.GetRequiredService<IRhiDevice>();
        uint layers = ClaySurface.All;
        try
        {
            StudyMesh? mesh = null;
            RenderScene? scene = null;
            if (!compare)
            {
                var renderer = host.Services.GetRequiredService<RendererSubsystem>();
                renderer.Materials!.RegisterSurface(ClayMaterial.Surface, ClayMaterial.Module);
                scene = renderer.Scene;
                scene.Camera = CameraState.CreateDefault(width, height);
                scene.Camera.NearPlane = Distance - 2;
                scene.Camera.FarPlane = Distance + 2;
                scene.Exposure = beauty ? .93f : 1;
                if (beauty)
                {
                    var sky = scene.Sky;
                    sky.SkyIntensity = .72f;
                    sky.IblIntensity = .72f;
                    sky.GroundAlbedo = new Vector3(.18f, .2f, .24f);
                    scene.Sky = sky;
                }
                scene.VignetteStrength = beauty ? .16f : 0;
                scene.BloomIntensity = beauty ? .07f : 0;
                scene.BloomThreshold = 1.6f;
                mesh = new StudyMesh(study, host.Services.GetRequiredService<ContentManager>(), scene);
            }

            void SetView(float yaw, float pitch, float zoom, bool heat, Framing framing, uint mask)
            {
                var (focus, scale) = Frame(framing);
                if (scene is null)
                {
                    Studio.C.Focus = focus;
                    Studio.C.Camera = new Float4(Cos(yaw), Sin(yaw), pitch, scale * zoom);
                    Studio.C.Mode = new Float4(heat ? 2 : 1, 0, mask, 0);
                    return;
                }
                var target = new Vector3(focus.x, focus.y, focus.z);
                var rotation = Matrix4x4.CreateRotationX(-pitch) * Matrix4x4.CreateRotationY(-yaw);
                var facing = Vector3.TransformNormal(Vector3.UnitZ, rotation);
                mesh!.Update(mask, framing == Framing.Head, new Vector4(facing, 0));
                scene.Camera.Position = target + facing * Distance;
                scene.Camera.Target = target;
                scene.Camera.Up = Vector3.TransformNormal(Vector3.UnitY, rotation);
                scene.Camera.FovYRadians = 2 * Atan(1 / (Distance * scale * zoom));
                scene.SunLight = new DirectionalLight
                {
                    Direction = Vector3.TransformNormal(Vector3.Normalize(new Vector3(.92f, -.61f, -.58f)), rotation),
                    Color = Vector3.One, Intensity = 3, CastsShadows = true
                };
                // Keep the studio rig fixed to the turntable, not the close-up focus.
                Vector3 Lamp(float x, float y, float z) =>
                    new Vector3(0, .68f, .025f) + Vector3.TransformNormal(new Vector3(x, y, z), rotation);
                scene.PointLights[0] = PointLight.Create(Lamp(3, 1, 3), 12, new(.90f, .95f, 1), 48);
                scene.PointLights[1] = PointLight.Create(Lamp(-1, -3, 2), 12, new(1, .88f, .76f), 24);
                scene.PointLights[2] = PointLight.Create(Lamp(3, 2, -2), 12, new(1, .94f, .87f), 58);
                scene.PointLightCount = 3;
            }

            if (capture)
            {
                // Drain initial uploads before giving each shot one full jitter cycle.
                const int jitterCycle = 16;
                const int beautySamples = 64;
                if (!compare)
                {
                    SetView(beauty ? .22f : 0, beauty ? .025f : 0, beauty ? .8f : 1,
                        false, beauty ? Framing.Head : Framing.Body, layers);
                    host.RunFrames(jitterCycle);
                }

                void Save(string name, float yaw, Framing shot, uint mask, bool shadows = true,
                    float pitch = 0, float zoom = 1)
                {
                    SetView(yaw, pitch, zoom, name == "error", shot, mask);
                    if (scene is not null)
                    {
                        scene.SunLight.CastsShadows = shadows;
                        scene.ResetMotionHistory();
                    }
                    int frames = beauty ? beautySamples : compare ? 1 : jitterCycle;
                    for (int i = 0; i < frames; i++)
                    {
                        host.Tick(1f / 60);
                    }
                    string prefix = compare ? "HeadLab" : "HeadLab-Standard";
                    string output = beauty
                        ? Path.GetFullPath(outputPath!)
                        : Path.Combine(Path.GetTempPath(), $"{prefix}-{device.BackendName}-{name}.png");
                    if (!GameTestVisualCapture.TryCapturePng(device, output))
                    {
                        throw new InvalidOperationException($"Could not capture {output}");
                    }
                    Console.WriteLine(output);
                }
                if (beauty)
                {
                    Save("beauty", .22f, Framing.Head, layers, pitch: .025f, zoom: .8f);
                }
                else
                {
                    foreach (var (name, yaw, shot) in new[]
                    {
                        ("front", 0f, Framing.Body), ("quarter", .68f, Framing.Body), ("side", PI / 2, Framing.Body),
                        ("back", PI, Framing.Body), ("error", .68f, Framing.Body), ("head", 0f, Framing.Head),
                        ("paw", -.38f, Framing.Paw), ("feet", .33f, Framing.Feet), ("tail", 2.15f, Framing.Tail)
                    })
                    {
                        if (compare || name != "error")
                        {
                            Save(name, yaw, shot, layers);
                        }
                    }
                }
                if (args.Contains("--layers"))
                {
                    foreach (var (key, bit) in Layers)
                    {
                        Save($"without-{key}", 0, Framing.Head, layers ^ bit);
                    }
                    if (!compare)
                    {
                        Save("without-shadows", .68f, Framing.Body, layers, shadows: false);
                    }
                }
                return;
            }
            var platform = host.Services.GetRequiredService<IPlatformSubsystem>();
            device.ConfigureSwapChain(platform.Window.NativeHandle, width, Size);
            var input = platform.Input;
            float angle = 0, tilt = 0, zoom = 1;
            Framing framing = Framing.Body;
            bool heat = false;
            while (!platform.Window.IsClosing && !input.WasKeyPressed(KeyCode.Escape))
            {
                if (compare && input.WasKeyPressed(KeyCode.H))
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
                    scene?.ResetMotionHistory();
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
                    scene?.ResetMotionHistory();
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

    static string? Option(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length
            ? args[index + 1]
            : null;
    }

    // Match the orthographic reference with a long lens and a tight depth interval.
    const float Distance = 64;

    static (Float4 Focus, float Scale) Frame(Framing framing) => framing switch
    {
        Framing.Head => (new Float4(0f, 1.132f, .18f, 1f), 3.1f),
        Framing.Paw => (new Float4(.594f, .707f, .117f, 0f), 5.6f),
        Framing.Feet => (new Float4(0f, .132f, .074f, 0f), 3.4f),
        Framing.Tail => (new Float4(0f, .524f, -.205f, 0f), 5.4f),
        _ => (new Float4(0f, .68f, .025f, 0f), 1.32f)
    };
}
