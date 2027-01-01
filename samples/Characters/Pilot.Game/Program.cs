using System.Diagnostics;
using System.Numerics;
using System.Runtime.Versioning;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Compression;
using Aibou.Content.Pak;
using Aibou.Core.Hosting;
using Aibou.Generated;
using Aibou.Platform;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.Rendering.Anime;
using Aibou.Rendering.Lighting;
using Aibou.RHI;
using Aibou.RHI.D3D12;

[assembly: SupportedOSPlatform("windows10.0")]

using var packages = new MultiPakContentProvider(Path.Combine(AppContext.BaseDirectory, "Content"),
    PakCompressionCodecs.CreateRegistry());
var pilot = await Characters.Pilot.LoadAsync(packages);
Console.WriteLine($"{pilot.Mesh.Name}: {pilot.Mesh.Lods.Length} LODs, {pilot.Mesh.MorphTargets.Length} morphs, " +
    $"{pilot.Skeleton.Joints.Length} joints, {pilot.Springs.Length} springs");
const uint Size = 900;
using var host = AibouHostBuilder.Create()
    .UseWindowsPlatform(o =>
    {
        o.Title = "Aibou — Walking Pilot";
        o.Width = o.Height = Size;
        o.Resizable = false;
    })
    .UseD3D12RHI(o => o.InitialWidth = o.InitialHeight = Size)
    .AddContentSystem().AddAnimationSystem()
    .AddStandard3DRenderer(o =>
    {
        o.Width = o.Height = Size;
        o.EnableSky = o.EnableBloom = o.EnableProbeGi = false;
        o.EnableTaa = o.EnableFxaa = o.EnableFxaaAfterTaa = true;
        o.TaaHistoryWeight = .78f;
        o.TaaSharpening = 0;
        o.ClearColor = new(.565f, .584f, .631f);
    }).Build();
host.Start();
var platform = host.Services.GetRequiredService<IPlatformSubsystem>();
var window = platform.Window;
host.Services.GetRequiredService<IRHIDevice>().ConfigureSwapChain(window.NativeHandle, window.Width, window.Height);
var renderer = host.Services.GetRequiredService<RendererSubsystem>();
renderer.Materials!.RegisterSurface(AnimeSurface.Surface, AnimeSurface.Module);
var scene = renderer.Scene;
using var actor = new AnimeActor(pilot, host.Services.GetRequiredService<ContentManager>(),
    host.Services.GetRequiredService<IAnimationSystem>(), scene);
scene.Camera = CameraState.CreateDefault(Size, Size);
scene.Camera.Target = Vector3.UnitY * .85f;
scene.Camera.FovYRadians = .4f;
scene.Tonemap = TonemapMode.None;
scene.Exposure = 1;
scene.VignetteStrength = 0;
scene.SunLight = new DirectionalLight
{
    Direction = Vector3.Normalize(new Vector3(.3f, -.8f, -.55f)), Color = Vector3.One, Intensity = 1, CastsShadows = true
};
var clock = Stopwatch.StartNew();
float time = 0;
int frames = args.Contains("--smoke") ? 120 : int.MaxValue;
while (!window.IsClosing && frames-- > 0 && !platform.Input.WasKeyPressed(KeyCode.Escape))
{
    float now = (float)clock.Elapsed.TotalSeconds;
    float delta = Math.Clamp(now - time, .0001f, .05f);
    time = now;
    Vector3 direction = new(MathF.Sin(time * .5f), 0, MathF.Cos(time * .5f));
    scene.Camera.Position = scene.Camera.Target + direction * 4.5f;
    actor.Animate(direction, Quaternion.Identity, AnimePose.Walk, time % 1, delta);
    host.Tick(delta);
}
