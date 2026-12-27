using System.Numerics;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.Materials;
using Aibou.RHI.Shaders.Graph;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using PackagedSdkReplay.Library;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ShaderSurfaceDiagnosticsTests
{
    [Fact]
    public void Create_ReportsRegisteredSurfaceAndActualCachedVariantWithLiveMaterialData()
    {
        using var device = new MaterialShaderTests.CountingFakeRHIDevice();
        var library = new ShaderLibrary(
            device,
            new MaterialShaderTests.FakeShaderCompiler(),
            graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());

        ShaderContract sourceContract = M3GlazeShader.Module.Contract!;
        ShaderSurfaceDescriptor sourceDescriptor = Assert.Single(sourceContract.Surfaces);
        var descriptor = new ShaderSurfaceDescriptor(
            sourceDescriptor.AssetId,
            sourceDescriptor.Name,
            sourceDescriptor.ProgramIds,
            sourceDescriptor.Family,
            sourceDescriptor.Passes,
            sourceDescriptor.HasEvaluator,
            sourceDescriptor.MaxDisplacement,
            sourceDescriptor.HasCoverage,
            sourceDescriptor.HasLightEvaluator,
            layoutVersion: 3,
            parameters: [new ShaderSurfaceParameterDescriptor("Pigment", 1, isVector: true, 0.2f, 0.3f, 0.4f, 1.0f)],
            usesCustom0Texture: sourceDescriptor.UsesCustom0Texture);
        var contract = new ShaderContract(
            sourceContract.AssetId,
            sourceContract.Name,
            sourceContract.Kind,
            sourceContract.Entries,
            sourceContract.Resources,
            sourceContract.Dependencies,
            sourceContract.VariantDomains,
            sourceContract.Programs,
            [descriptor],
            sourceContract.LogicalPath,
            sourceContract.Compatibility,
            sourceContract.SchemaVersion,
            sourceContract.RequiredFeatures);
        var module = new GeneratedShaderModule(
            M3GlazeShader.Module.Name,
            M3GlazeShader.Module.Artifacts,
            M3GlazeShader.Module.Entries,
            M3GlazeShader.Module.RequiredFeatures,
            contract);

        var registry = new MaterialRegistry(library);
        MaterialTemplate template = registry.RegisterSurface(M3GlazeShader.Surface, module);
        ShaderAsset asset = template.Shader;
        var material = new MaterialInstance(template);
        Assert.True(template.TryGetParameterId("Pigment", out MaterialParamId pigment));
        material.SetColor(pigment, new Vector4(0.8f, 0.7f, 0.6f, 1f));
        material.SetTexture(MaterialTextureSlot.Custom0, new RHITextureHandle(24), 8);

        PipelineVariantKey key = new(
            asset.Id,
            ShaderPassId.ForwardMain,
            PipelineVariantCache.TargetLayoutForwardMain,
            material.RenderState,
            material.GetPermutationKey(ShaderPassId.ForwardMain));
        _ = library.Pipelines.Get(key);
        var plan = new ShaderVariantPlan(
            [new ShaderVariantPlanEntry(key, Array.Empty<ShaderStageRequest>())],
            Array.Empty<ShaderVariantPlanAxisCount>(),
            [new ShaderVariantPlanRejection("pass", "M3Glaze / MeshletForward", "Coverage is unsupported on meshlet paths.")],
            candidateCount: 2,
            includedCandidateCount: 1,
            deduplicatedCandidateCount: 0);

        ShaderSurfaceDiagnosticsSnapshot snapshot = ShaderSurfaceDiagnostics.Create(asset, library.Pipelines, plan, material);

        Assert.Equal(M3GlazeShader.Surface, snapshot.SurfaceReference);
        Assert.Equal(Guid.Parse(sourceContract.AssetId), snapshot.ContractAssetId);
        Assert.Equal(Guid.Parse(sourceDescriptor.AssetId), snapshot.SurfaceId);
        Assert.Equal("M3Glaze", snapshot.SurfaceName);
        Assert.Equal(ShaderSurfaceFamily.Standard, snapshot.Family);
        Assert.Contains("declaring the Standard family", snapshot.FamilySelectionReason);
        Assert.Equal(new[] { "Evaluate", "EvaluateLight" }, snapshot.Providers);
        Assert.Empty(snapshot.Bindings);
        var rendererTexture = Assert.Single(snapshot.RendererBindings, binding => binding.Name == "custom0Tex");
        Assert.True(rendererTexture.IsRendererOwned);
        Assert.Equal(1u, rendererTexture.Group);
        Assert.Equal(8u, rendererTexture.Binding);
        Assert.Equal(4u, rendererTexture.Register);
        Assert.Equal(10u, rendererTexture.RuntimeBindingSlot);
        Assert.True(rendererTexture.IsBound);
        Assert.Contains(snapshot.RendererBindings, binding => binding.Name == "linearWrap" && binding.IsRendererOwned);
        Assert.Equal(3, snapshot.LayoutVersion);
        var parameter = Assert.Single(snapshot.Parameters);
        Assert.Equal("Pigment", parameter.Name);
        Assert.Equal(1, parameter.Row);
        Assert.True(parameter.IsVector);
        Assert.Equal(0.2f, parameter.X);
        var runtimeParameter = Assert.Single(snapshot.RuntimeParameters);
        Assert.Equal("Pigment", runtimeParameter.Name);
        Assert.Equal(1, runtimeParameter.Row);
        Assert.True(runtimeParameter.IsVector);
        Assert.Equal(0.8f, runtimeParameter.X);
        Assert.Equal(0.7f, runtimeParameter.Y);
        Assert.Equal(0.6f, runtimeParameter.Z);
        Assert.Equal(1f, runtimeParameter.W);
        Assert.Equal(key, snapshot.SelectedVariant);
        Assert.Equal(key, Assert.Single(snapshot.CachedVariants).Key);
        Assert.Contains("normalized feature flags", Assert.Single(snapshot.CachedVariants).SelectionReason);
        var unsupported = Assert.Single(snapshot.UnsupportedPaths);
        Assert.Equal("pass: M3Glaze / MeshletForward", unsupported.Path);
        Assert.Contains("unsupported", unsupported.Reason);
    }
}
