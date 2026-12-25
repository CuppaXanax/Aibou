using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.Shaders;
using Aibou.UnitTests;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class MaterialSurfaceM5SteadyStateE2ETests
{
    [Fact]
    public void DynamicTypedMaterialEdits_AllocateNothingAndDoNotGrowShaderCaches()
    {
        using IAibouHost host = MaterialShaderE2ETests.CreateWarpHost();
        host.Start();

        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Materials!.RegisterSurface(M5SlidingTint.Surface, M5SlidingTint.Module);
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 4f), Vector3.Zero);
        renderer.Scene.Tonemap = TonemapMode.None;
        renderer.Scene.OutputEncoding = OutputEncoding.Passthrough;
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = -Vector3.UnitZ,
            Color = Vector3.One,
            Intensity = 1f,
            CastsShadows = false
        };
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;

        AssetHandle<AibouMaterial> material = content.RegisterMaterial(new AibouMaterial
        {
            Name = "M5SteadyStateTint",
            ShaderSurfaceContractId = M5SlidingTint.Surface.ContractAssetId,
            ShaderSurfaceId = M5SlidingTint.Surface.SurfaceId,
            Vectors = { [MaterialParameterNames.BaseColor] = Vector4.One }
        });
        AssetHandle<AibouMesh> quad = content.RegisterMesh(
            MaterialShaderE2ETests.CreateVerticalQuad(1.6f, 1.6f));
        uint instanceId = renderer.Scene.AddInstance(quad, material, Matrix4x4.Identity);

        Assert.True(M5SlidingTint.Parameters.SetTint(
            renderer.Scene, instanceId, new Vector4(1f, 0.08f, 0.08f, 1f)));
        host.RunFrames(3);
        byte[] redFrame = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out uint height);
        var probe = MaterialShaderE2ETests.ProjectWorldToPixel(
            renderer.Scene.Camera, Vector3.Zero, width, height);
        var redPixel = MaterialShaderE2ETests.Pixel(redFrame, width, probe.X, probe.Y);
        Assert.True(redPixel.R > redPixel.G + 20 && redPixel.R > redPixel.B + 20,
            $"The typed Tint parameter should affect the rendered material, got {redPixel}.");

        Assert.True(renderer.Materials.TryGetTemplate(
            M5SlidingTint.Surface, out MaterialTemplate? template));
        ShaderAsset shader = template!.Shader;
        int cachedVariantCount = renderer.ShaderLibrary!.Pipelines.GetCachedSurfaceVariants(shader).Count;
        Assert.True(cachedVariantCount > 0, "Warmup should create the surface's steady-state pipeline variants.");
        int compiledShaderVariants = renderer.ShaderLibrary.VariantCache.CompiledCount;
        int createdPipelines = renderer.ShaderLibrary.Pipelines.CreatedCount;
        int pipelineMisses = renderer.ShaderLibrary.Pipelines.MissCount;

        int edit = 0;
        Vector4[] tints =
        [
            new(0.7f, 0.2f, 0.3f, 1f),
            new(0.3f, 0.8f, 0.2f, 1f),
            new(0.2f, 0.3f, 0.9f, 1f),
            new(0.9f, 0.7f, 0.2f, 1f)
        ];
        void EditAndRender()
        {
            Vector4 tint = tints[edit++ % tints.Length];
            Assert.True(M5SlidingTint.Parameters.SetTint(renderer.Scene, instanceId, tint));
            Assert.True(M5SlidingTint.Parameters.SetSlide(renderer.Scene, instanceId, tint.X * .5f));
            host.RunFrames(1);
        }

        AllocationGate.AssertZeroAllocation(EditAndRender, warmupFrames: 12, measuredFrames: 30);

        Assert.True(M5SlidingTint.Parameters.SetSlide(renderer.Scene, instanceId, .5f));
        Assert.True(M5SlidingTint.Parameters.SetTint(
            renderer.Scene, instanceId, new Vector4(0.05f, 1f, 0.05f, 1f)));
        host.RunFrames(2);
        byte[] greenFrame = MaterialShaderE2ETests.ReadBackbuffer(host, out width, out height);
        // Beyond the original quad's right edge (0.8), inside its displaced edge (1.3).
        var moved = MaterialShaderE2ETests.ProjectWorldToPixel(
            renderer.Scene.Camera, new Vector3(1.05f, 0, 0), width, height);
        var greenPixel = MaterialShaderE2ETests.Pixel(greenFrame, width, moved.X, moved.Y);
        Assert.NotEqual(greenPixel, MaterialShaderE2ETests.Pixel(greenFrame, width, 0, 0));
        Assert.True(greenPixel.G > greenPixel.R + 20 && greenPixel.G > greenPixel.B + 20,
            $"Repeated typed edits should remain visible without changing the pipeline key, got {greenPixel}.");

        Assert.Equal(cachedVariantCount,
            renderer.ShaderLibrary.Pipelines.GetCachedSurfaceVariants(shader).Count);
        Assert.Equal(compiledShaderVariants, renderer.ShaderLibrary.VariantCache.CompiledCount);
        Assert.Equal(createdPipelines, renderer.ShaderLibrary.Pipelines.CreatedCount);
        Assert.Equal(pipelineMisses, renderer.ShaderLibrary.Pipelines.MissCount);
    }
}

[AibouShader("M5SlidingTint")]
[ShaderSurface("SlidingTint", ShaderSurfaceFamily.Standard)]
[SurfaceParameter("Tint", 0, 1f, 1f, 1f, 1f)]
[SurfaceParameter("Slide", 3, 0f)]
internal static partial class M5SlidingTint
{
    [VertexModifier(.5f)]
    internal static Float3 Displace(
        Float3 restPosition, Float3 position, Float3 normal, Float2 texCoord, float time,
        Float4 custom0, Float4 custom1, Float4 custom2, Float4 custom3) =>
        new Float3(ShaderMath.Clamp(custom3.x, -.5f, .5f), 0f, 0f);

    [SurfaceEvaluator]
    internal static SurfaceValues Evaluate(SurfaceValues input)
    {
        SurfaceValues output = input;
        output.BaseColor = input.BaseColor * input.Custom0.xyz;
        return output;
    }
}
