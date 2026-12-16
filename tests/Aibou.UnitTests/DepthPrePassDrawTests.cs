using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Platform.Web;
using Aibou.Rendering;
using Aibou.Rhi;
using Aibou.Rhi.WebGpu;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class DepthPrePassDrawTests
{
    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000", Justification = "The host-owned WebGPU device disposes its bridge during host shutdown.")]
    public void OpaqueMeshWithoutEyeOverlay_IsDrawnOnceInDepthPrePass()
    {
        var bridge = new NullWebGpuBridge { PreferredCanvasFormat = RhiFormat.R8G8B8A8_UNorm };
        using var host = AibouHostBuilder.Create()
            .UseWebPlatform(o =>
            {
                o.Width = 64;
                o.Height = 64;
            })
            .UseWebGpuRhi(o =>
            {
                o.InitialWidth = 64;
                o.InitialHeight = 64;
                o.Bridge = bridge;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = 64;
                o.Height = 64;
                o.EnableDepthPrePass = true;
                o.EnableSky = false;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
            })
            .Build();
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Scene.SunLight.CastsShadows = false;
        host.RunFrames(1);
        int emptyDraws = renderer.DrawCallsLastFrame;
        var content = host.Services.GetRequiredService<ContentManager>();
        var mesh = content.RegisterMesh(new AibouMesh
        {
            Vertices =
            [
                new AibouVertex { Position = new(-0.5f, -0.5f, 0f), Normal = Vector3.UnitZ },
                new AibouVertex { Position = new(0.5f, -0.5f, 0f), Normal = Vector3.UnitZ },
                new AibouVertex { Position = new(0f, 0.5f, 0f), Normal = Vector3.UnitZ }
            ],
            Indices = [0, 1, 2]
        });
        var material = content.RegisterMaterial(new AibouMaterial { Name = "DepthTestOpaque" });
        renderer.Scene.AddInstance(mesh, material, Matrix4x4.Identity);
        host.RunFrames(1);
        Assert.Equal(2, renderer.DrawCallsLastFrame - emptyDraws);

        var hair = content.RegisterMaterial(new AibouMaterial { Name = "DepthTestHair" });
        Assert.True(content.TryGetMaterial(hair, out var hairAsset));
        renderer.Materials!.Resolve(hair, hairAsset!).ConfigureHairMask();
        renderer.Scene.AddInstance(mesh, hair, Matrix4x4.Identity);
        host.RunFrames(1);
        int withoutOverlay = renderer.DrawCallsLastFrame;

        var eyes = content.RegisterMaterial(new AibouMaterial { Name = "DepthTestEyes" });
        Assert.True(content.TryGetMaterial(eyes, out var eyesAsset));
        renderer.Materials.Resolve(eyes, eyesAsset!).ConfigureEyesThroughHair();
        renderer.Scene.AddInstance(mesh, eyes, Matrix4x4.Identity);
        host.RunFrames(1);
        Assert.Equal(withoutOverlay + 1, renderer.DrawCallsLastFrame);
    }
}
