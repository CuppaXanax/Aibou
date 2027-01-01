using System.Diagnostics;
using System.Numerics;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.GameTest.Rendering;
using Aibou.Rendering;
using Aibou.Rendering.Anime;
using Aibou.Rendering.Lighting;
using Aibou.RHI;

namespace Aibou.Modeling.Studio;

/// <summary>Windowless stage. One live actor and device serve every view and frame.</summary>
public sealed class GpuStudio : IDisposable
{
    private readonly IAibouHost host;
    private readonly RenderScene scene;
    private readonly AnimeActor actor;
    private readonly AnimeCharacter model;
    private readonly int samples;
    private IRHIDevice Device => host.Services.GetRequiredService<IRHIDevice>();

    /// <summary>Starts the renderer and registers the actor once.</summary>
    public GpuStudio(uint size, AnimeCharacter character, Action<AibouHostBuilder, uint> configure, int samples = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(samples);
        this.samples = samples;
        model = character;
        size = checked(size * (uint)samples);
        var builder = AibouHostBuilder.Create();
        configure(builder, size);
        builder.AddContentSystem().AddAnimationSystem().AddStandard3DRenderer(o =>
        {
            o.Width = o.Height = size;
            o.EnableSky = o.EnableBloom = o.EnableProbeGi = false;
            o.EnableTaa = o.EnableFxaa = o.EnableFxaaAfterTaa = true;
            o.TaaHistoryWeight = .78f;
            o.TaaSharpening = 0;
            o.ClearColor = new(.565f, .584f, .631f);
        });
        host = builder.Build();
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Materials!.RegisterSurface(AnimeSurface.Surface, AnimeSurface.Module);
        scene = renderer.Scene;
        actor = new(character, host.Services.GetRequiredService<ContentManager>(),
            host.Services.GetRequiredService<IAnimationSystem>(), scene);
        scene.Camera = CameraState.CreateDefault(size, size);
        scene.Tonemap = TonemapMode.None;
        scene.Exposure = 1;
        scene.VignetteStrength = 0;
    }

    private void Frame(StudioView view, float yaw, float blink, float smile, Vector3 color, Vector3 direction,
        AnimePose? motion = null, float phase = 0)
    {
        var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        if (motion is AnimePose pose)
        {
            actor.Animate(view.Direction, rotation, pose, phase, 1f / 60,
                new(.52f * MathF.Sin(MathF.Tau * phase), 0, pose == AnimePose.Walk ? -5 : -.3f), blink, smile);
        }
        else
        {
            actor.Update(view.Direction, rotation, blink, smile);
        }
        float fov = view.Fov * MathF.PI / 180;
        float distance = view.Height * .5f / MathF.Tan(.5f * fov);
        scene.Camera.Target = Vector3.Cross(Vector3.UnitY, view.Direction) * view.CenterX + Vector3.UnitY * view.CenterY;
        scene.Camera.Position = scene.Camera.Target + view.Direction * distance;
        scene.Camera.FovYRadians = fov;
        scene.Camera.NearPlane = distance - 1;
        scene.Camera.FarPlane = distance + 1;
        scene.SunLight = new DirectionalLight
        {
            Direction = Vector3.Normalize(direction),
            Color = color,
            Intensity = 1,
            CastsShadows = true
        };
        host.Tick(1f / 60);
    }

    private Photo Capture()
    {
        if (!GameTestVisualCapture.TryCaptureBackBuffer(Device, out var frame) || frame is null)
        {
            throw new InvalidOperationException("No back buffer.");
        }
        GameTestFrameCapture resolved = samples == 1 ? frame : GameTestSupersampleResolver.Downsample(frame, samples);
        return new((int)resolved.Width, resolved.RgbaPixels.ToArray());
    }

    /// <summary>Resolve a motion-free still after a camera cut.</summary>
    public Photo Shoot(StudioView view, float blink = 0, float smile = 0)
    {
        scene.ResetMotionHistory();
        for (int i = 0; i < 12; i++)
        {
            Frame(view, 0, blink, smile, Vector3.One, new(.3f, -.8f, -.55f));
        }
        return Capture();
    }

    /// <summary>Time an uninterrupted orbit after warmup. Readback and PNG writes are excluded from CPU timing.</summary>
    public void Live(StudioView view, string output)
    {
        const int Frames = 120;
        bool walk = view.Name.StartsWith("walk", StringComparison.Ordinal);
        IRHIDevice device = Device;
        double cpu = 0;
        double fence = 0;
        double gpu = 0;
        int measured = 0;
        for (int i = -24; i < 2 * Frames; i++)
        {
            long start = Stopwatch.GetTimestamp();
            int frame = Math.Max(0, i) % Frames;
            float t = frame / (Frames - 1f);
            float phase = MathF.Tau * t;
            float blink = Math.Clamp(2 - Math.Abs(t - .5f) * 22, 0, 1);
            if (walk)
            {
                Frame(view, -.12f, blink, .13f, Vector3.One, new(.3f, -.8f, -.55f), AnimePose.Walk, i / 60f);
            }
            else
            {
                Frame(view with { Degrees = 55 * MathF.Sin(phase) }, -.44f * MathF.Sin(phase + .45f),
                    blink, t, Vector3.Lerp(new(1, .94f, .89f), new(.72f, .86f, 1), t),
                    new(MathF.Cos(phase), -.55f, -.6f), AnimePose.Idle, t);
            }
            if (i >= Frames && (walk ? frame is 0 or 8 or 15 or 23 or 30 or 38 or 45 or 53 : frame is 0 or 30 or 60 or 90 or 119))
            {
                Capture().Save(Path.Combine(output, $"{view.Name}{frame:D3}.png"));
            }
            if (i < 0 || i >= Frames)
            {
                continue;
            }
            cpu += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            fence += device.LastFrameFenceWaitMs;
            if (device.LastGpuFrameTimeMs > 0)
            {
                gpu += device.LastGpuFrameTimeMs;
                measured++;
            }
        }
        int bones = host.Services.GetRequiredService<RendererSubsystem>().BoneMatricesUsedLastFrame;
        if (bones < 2)
        {
            throw new InvalidOperationException("No skinning palette submitted.");
        }
        scene.TryGetInstance(actor.Instance, out RenderInstance instance);
        int lod = instance.LastSelectedLod;
        Console.WriteLine($"{view.Name}: LOD {lod}, {model.Mesh.Lods[lod].IndexCount / 3} tris, {Frames} frames, {bones} palette slots; CPU tick {cpu / Frames:F2} ms (fence {fence / Frames:F2} ms), GPU {gpu / measured:F2} ms ({measured} timestamps)");
    }

    /// <summary>Capture a short fit study after allowing secondary chains to settle.</summary>
    public void Poses(StudioView view, string output)
    {
        foreach (AnimePose pose in new[] { AnimePose.Idle, AnimePose.Wave, AnimePose.Reach, AnimePose.Spread })
        {
            scene.ResetMotionHistory();
            for (int i = 0; i < 36; i++)
            {
                Frame(view, -.18f, 0, .35f, Vector3.One, new(.3f, -.8f, -.55f), pose, i / 120f);
            }
            Capture().Save(Path.Combine(output, $"{pose}.png"));
        }
    }

    /// <summary>Drains the device before removing the actor and stopping the host.</summary>
    public void Dispose()
    {
        Device.WaitIdle();
        actor.Dispose();
        host.Dispose();
    }
}
