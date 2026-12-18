using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.PostProcess;
using Aibou.Rendering.Shaders;
using Aibou.Rhi.Shaders.Graph;
using Aibou.UnitTests;
using Xunit;
using static Aibou.IntegrationTests.MaterialShaderE2ETests;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class PostProcessAndMaterialDomainE2ETests
{
    [Fact]
    public void FilmicParametricAndAgX_D3D12Warp_RenderMonotonicallyIncreasingBrightness()
    {
        using IAibouHost host = CreateWarpHost(o =>
        {
            o.EnableTaa = false;
            o.EnableBloom = false;
            o.EnableFxaa = false;
        });
        host.Start();

        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        renderer.Scene.SunLight.Intensity = 0f;
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;
        renderer.Scene.VignetteStrength = 0f;

        var mesh = content.RegisterMesh(CreateVerticalQuad(2f, 2f));
        var material = content.RegisterMaterial(new AibouMaterial
        {
            Name = "TonemapMonotonic",
            ShaderTemplate = ShaderLibrary.UnlitTemplateName,
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = Vector4.Zero,
                [MaterialParameterNames.Emissive] = new Vector4(1f, 1f, 1f, 0f)
            }
        });
        renderer.Scene.AddInstance(mesh, material, Matrix4x4.Identity);

        foreach (TonemapMode mode in new[] { TonemapMode.FilmicParametric, TonemapMode.AgX })
        {
            renderer.Scene.Tonemap = mode;
            (byte R, byte G, byte B, byte A) Render(float exposure)
            {
                renderer.Scene.Exposure = exposure;
                host.RunFrames(2);
                byte[] image = ReadBackbuffer(host, out uint width, out _);
                return Pixel(image, width, (int)width / 2, (int)width / 2);
            }

            var dim = Render(0.5f);
            var medium = Render(1f);
            var bright = Render(16f);
            float dimLuma = Luma(dim);
            float mediumLuma = Luma(medium);
            float brightLuma = Luma(bright);
            Assert.True(float.IsFinite(dimLuma) && float.IsFinite(mediumLuma) && float.IsFinite(brightLuma),
                $"{mode} produced non-finite pixel brightness.");
            Assert.True(mediumLuma > dimLuma, $"{mode} inverted 0.5x and 1x brightness: {dimLuma:F1}, {mediumLuma:F1}.");
            Assert.True(brightLuma > mediumLuma, $"{mode} inverted 1x and 16x brightness: {mediumLuma:F1}, {brightLuma:F1}.");
        }
    }

    [Fact]
    public void PostProcessGraph_D3D12Warp_ModifiesPixelsAndHasZeroSteadyStateAllocations()
    {
        using IAibouHost host = CreateWarpHost(o =>
        {
            o.EnableTaa = false;
            o.EnableBloom = false;
            o.EnableFxaa = false;
        });
        host.Start();

        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        renderer.Scene.SunLight.Intensity = 0f;
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;
        renderer.Scene.VignetteStrength = 0f;
        renderer.Scene.BloomIntensity = 0f;

        var mesh = content.RegisterMesh(CreateVerticalQuad(2f, 2f));
        var material = content.RegisterMaterial(new AibouMaterial
        {
            Name = "PostProcessSource",
            ShaderTemplate = ShaderLibrary.UnlitTemplateName,
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = Vector4.Zero,
                [MaterialParameterNames.Emissive] = new Vector4(0.1f, 0.65f, 0.9f, 0f)
            }
        });
        renderer.Scene.AddInstance(mesh, material, Matrix4x4.Identity);
        host.RunFrames(2);
        byte[] before = ReadBackbuffer(host, out uint width, out _);

        var graphBuilder = new ShaderGraphBuilder("Post/WarmBoost", MaterialDomain.PostProcess);
        Expr<Vector3> sceneColor = graphBuilder.SceneColor();
        Expr<Vector3> saturated = graphBuilder.Saturation(sceneColor, 1.8f);
        Expr<Vector3> contrasted = graphBuilder.Contrast(saturated, 1.3f);
        graphBuilder.OutputColor(contrasted);
        ShaderAsset shader = renderer.ShaderLibrary!.RegisterShaderGraph(graphBuilder.Build());
        var template = new MaterialTemplate(shader.Name, shader, ShadingModelId.Unlit);
        renderer.Materials!.RegisterTemplate(template);
        var instance = new MaterialInstance(template);
        renderer.Scene.PostProcessMaterials.Add(new PostProcessMaterialEntry(instance, PostProcessStage.AfterTonemapping));

        host.RunFrames(3);
        byte[] after = ReadBackbuffer(host, out width, out _);
        long difference = 0;
        for (int i = 0; i < before.Length; i += 4)
        {
            difference += Math.Abs(before[i] - after[i]);
            difference += Math.Abs(before[i + 1] - after[i + 1]);
            difference += Math.Abs(before[i + 2] - after[i + 2]);
        }
        Assert.True(difference > 1000, $"Expected the post-process graph to modify backbuffer pixels, total RGB difference was {difference}.");
        Assert.Contains(renderer.RenderGraphPasses, pass => pass.Name == "CustomPostProcessPass.AfterTonemapping");

        host.RunFrames(30);
        AllocationGate.AssertZeroAllocation(() => host.RunFrames(1));
    }
}
