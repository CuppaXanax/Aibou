using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.GameTest.Rendering;
using Aibou.Modeling;
using Aibou.Modeling.Studio;
using Aibou.Rendering;
using Aibou.Rendering.Anime;
using Aibou.Rendering.Lighting;
using Aibou.RHI;
using Aibou.RHI.D3D12;

namespace Pilot;

internal sealed class GpuStudio : IDisposable
{
    private readonly IAibouHost host;
    private readonly RenderScene scene;
    private Action? remove;

    [System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]
    private static void Configure(AibouHostBuilder builder, uint size)
        => builder.UseD3D12RHI(o => o.InitialWidth = o.InitialHeight = size);

    public GpuStudio(uint size)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            throw new PlatformNotSupportedException("--gpu needs Windows 10 and D3D12.");
        }
        var builder = AibouHostBuilder.Create();
        Configure(builder, size);
        builder.AddContentSystem().AddStandard3DRenderer(o =>
        {
            o.Width = o.Height = size;
            o.EnableSky = o.EnableBloom = o.EnableProbeGi = false;
            o.EnableTaa = true;
            o.ClearColor = new(.565f, .584f, .631f);
        });
        host = builder.Build();
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Materials!.RegisterSurface(AnimeSurface.Surface, AnimeSurface.Module);
        scene = renderer.Scene;
        scene.Camera = CameraState.CreateDefault(size, size);
        scene.Tonemap = TonemapMode.None;
        scene.Exposure = 1;
        scene.VignetteStrength = 0;
    }

    public Photo Shoot(StudioView view, AibouMesh[] parts, AibouTexture decal, Func<AibouVertex, Vector3> deform)
    {
        remove?.Invoke();
        AibouMesh mesh = Forms.Join(view.Name, parts);
        foreach (ref AibouVertex vertex in mesh.Vertices.AsSpan())
        {
            vertex.Position = deform(vertex);
            if (vertex.TexCoord1.X == (float)AnimeKind.Face && vertex.Position.Z > .05f)
            {
                vertex.Color.W *= Head.Smooth(.1f, .6f, Math.Abs(vertex.Position.X) * 10);
                if (Math.Abs(view.Direction.X) > .94f && Math.Abs(vertex.Position.X) < .01f)
                {
                    vertex.Color.W = .85f;
                }
            }
        }
        var content = host.Services.GetRequiredService<ContentManager>();
        var texture = content.RegisterTexture(decal);
        var material = content.RegisterMaterial(new AibouMaterial
        {
            Name = view.Name,
            ShaderSurfaceContractId = AnimeSurface.Surface.ContractAssetId,
            ShaderSurfaceId = AnimeSurface.Surface.SurfaceId,
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
            CullMode = MaterialCullMode.None,
            Scalars = { [MaterialParameterNames.OutlineWidth] = .00165f },
            Vectors = { [MaterialParameterNames.OutlineColor] = new(.006f, .006f, .014f, 1) },
            Textures = { [MaterialParameterNames.Custom0] = texture }
        });
        var geometry = content.RegisterMesh(mesh);
        uint instance = scene.AddInstance(geometry, material, Matrix4x4.Identity);
        remove = () =>
        {
            scene.RemoveInstance(instance);
            content.Release(geometry);
            content.Release(material);
            content.Release(texture);
        };
        float fov = view.Fov * MathF.PI / 180;
        float distance = view.Height * .5f / MathF.Tan(.5f * fov);
        scene.Camera.Target = new(view.CenterX, view.CenterY, 0);
        scene.Camera.Position = scene.Camera.Target + view.Direction * distance;
        scene.Camera.FovYRadians = fov;
        scene.Camera.NearPlane = distance - 1;
        scene.Camera.FarPlane = distance + 1;
        scene.SunLight = new DirectionalLight
        {
            Direction = Vector3.Normalize(new(.3f, -.8f, -.55f)),
            Color = Vector3.One,
            Intensity = 1,
            CastsShadows = true
        };
        scene.ResetMotionHistory();
        host.RunFrames(16);
        if (!GameTestVisualCapture.TryCaptureBackBuffer(host.Services.GetRequiredService<IRHIDevice>(), out var frame) || frame is null)
        {
            throw new InvalidOperationException($"No back buffer for {view.Name}.");
        }
        return new((int)frame.Width, frame.RgbaPixels.ToArray());
    }

    public void Dispose()
    {
        host.Services.GetRequiredService<IRHIDevice>().WaitIdle();
        host.Dispose();
    }
}
