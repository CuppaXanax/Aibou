using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Authoring;
using Aibou.Rendering.Domains;
using Aibou.Rendering.Shaders;
using Aibou.Rhi.Shaders.Graph;
using Aibou.UnitTests;
using Xunit;
using static Aibou.IntegrationTests.MaterialShaderE2ETests;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class MaterialDomainRenderTests
{
    private readonly record struct Ink(Vector4 Tint) : IMaterialSurface
    {
        public Surface Evaluate(SurfaceInput input) => new(Tint);
        public void WriteParameters(MaterialWriter writer) => writer.Write(nameof(Tint), 0, Tint);
    }

    [Theory]
    [InlineData(MaterialDomain.Decal)]
    [InlineData(MaterialDomain.Volume)]
    [InlineData(MaterialDomain.Particle)]
    [InlineData(MaterialDomain.Canvas)]
    public void GraphAsset_D3D12_ProjectsTexturedDomainAndRespondsToSceneChanges(MaterialDomain domain)
    {
        using IAibouHost host = PrismGpuFixture.CreateHost("d3d12", 128, 128, o =>
        {
            o.EnableSky = false;
            o.EnableSsao = false;
            o.EnableProbeGi = false;
            o.ShadowMapSize = 128;
            o.EnableDepthPrePass = true;
            o.EnableTaa = false;
            o.EnableBloom = false;
            o.EnableFxaa = false;
            o.ClearColor = new Color4(0f, 0f, 0f, 1f);
        });
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        RenderScene scene = renderer.Scene;
        scene.Camera = MakeCamera(domain == MaterialDomain.Particle ? new Vector3(3, 0, 0) : new Vector3(0, 0, 3), Vector3.Zero);
        scene.VignetteStrength = 0;
        scene.SunLight.Intensity = 0;
        scene.SunLight.CastsShadows = false;
        scene.Sky.SkyIntensity = 0;
        scene.Sky.IblIntensity = 0;

        ShaderGraph graph = MaterialDomainDraws.CreateGraph($"Domains/{domain}", domain);
        ShaderGraphAsset asset = ShaderGraphAsset.Create($"game:{domain}", graph);
        renderer.Materials!.RegisterGraph(ShaderGraphAssetCodec.Deserialize(ShaderGraphAssetCodec.Serialize(asset)), ShadingModelId.Unlit);
        var material = Material.Create("TexturedDomain", new Ink(new Vector4(0, 1, 0, 0.5f)))
            .Build(content, 4, 4, shaderTemplate: asset.AssetId);
        var draws = new MaterialDomainDraws(renderer, content);
        uint receiver = 0;
        if (domain == MaterialDomain.Decal)
        {
            var black = content.RegisterMaterial(new AibouMaterial
            {
                Name = "Receiver",
                ShaderTemplate = ShaderLibrary.UnlitTemplateName,
                Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0, 0, 0, 1) }
            });
            receiver = scene.AddInstance(content.RegisterMesh(CreateVerticalQuad(2, 2)), black, Matrix4x4.Identity);
        }

        uint id = domain switch
        {
            MaterialDomain.Decal => draws.AddDecal(material, Matrix4x4.Identity),
            MaterialDomain.Volume => draws.AddVolume(material, Matrix4x4.CreateScale(1, 1, 0.25f)),
            MaterialDomain.Particle => draws.AddParticle(material, Vector3.Zero, Vector2.One),
            MaterialDomain.Canvas => draws.AddCanvas(material, new Vector2(48), new Vector2(32)),
            _ => throw new ArgumentOutOfRangeException(nameof(domain))
        };
        byte RenderGreen()
        {
            host.RunFrames(3);
            byte[] pixels = ReadBackbuffer(host, out uint w, out _);
            var center = Pixel(pixels, w, 64, 64);
            Assert.True(Pixel(pixels, w, 10, 10).G < 20, $"{domain} escaped bounds");
            Assert.True(center.R < 30 && center.B < 30, $"{domain} did not sample green: {center}");
            return center.G;
        }
        byte first = RenderGreen();
        Assert.True(first > 45, $"{domain} invisible: green={first}");
        switch (domain)
        {
            case MaterialDomain.Decal:
                Assert.True(scene.UpdateTransform(receiver, Matrix4x4.CreateTranslation(0, 0, -1)));
                Assert.True(RenderGreen() < 20, "Decal leaked onto a receiver outside the projection box");
                break;
            case MaterialDomain.Volume:
                Assert.True(scene.UpdateTransform(id, Matrix4x4.CreateScale(1, 1, 2)));
                Assert.True(RenderGreen() > first + 20, "Increasing the medium path did not increase opacity");
                break;
            case MaterialDomain.Particle:
                scene.Camera = MakeCamera(new Vector3(0, 0, 3), Vector3.Zero);
                Assert.InRange((int)RenderGreen(), first - 2, first + 2);
                break;
            case MaterialDomain.Canvas:
                scene.Camera = MakeCamera(new Vector3(20, 5, 3), new Vector3(20, 5, 0));
                Assert.InRange((int)RenderGreen(), first - 2, first + 2);
                var overlay = Material.Create("SharedSurface", new Ink(new Vector4(0, 1, 0, 0.5f))).Build(content, 4, 4);
                uint overlayId = draws.AddCanvas(overlay, new Vector2(48), new Vector2(32));
                Assert.True(RenderGreen() > first + 2, "Two half-transparent overlays must accumulate");
                Assert.True(scene.RemoveInstance(overlayId));
                break;
        }
        Assert.True(scene.RemoveInstance(id));
        Assert.True(RenderGreen() < 20);
    }
}
