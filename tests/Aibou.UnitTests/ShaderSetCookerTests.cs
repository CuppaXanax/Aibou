using Aibou.Content.Assets;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.WebGpu;
using Aibou.Shaders.Cooker;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ShaderSetCookerTests
{
    [Fact]
    public void EnumeratePipelineVariants_IsStableAndCoversMaterialsPassesAndCapabilityTiers()
    {
        ShaderAsset shader = CreateShader();
        ShaderSetMaterial opaque = new(
            "opaque",
            shader,
            ShaderFeatureFlags.Skinned | ShaderFeatureFlags.NormalMap | ShaderFeatureFlags.Instanced,
            ShadingModelId.Pbr,
            RenderStateKey.Create(RhiCullMode.Back, RhiBlendMode.Opaque, RhiDepthMode.ReadWriteLessEqual));
        ShaderSetMaterial transparent = new(
            "transparent",
            shader,
            ShaderFeatureFlags.AlphaTest | ShaderFeatureFlags.DoubleSided,
            ShadingModelId.MToon,
            RenderStateKey.Create(RhiCullMode.None, RhiBlendMode.AlphaBlend, RhiDepthMode.ReadOnlyLessEqual));
        ShaderSetTier basic = new("basic", ShaderCapabilityFlags.None,
        [
            new(ShaderPassId.ForwardMain, PipelineVariantCache.TargetLayoutForwardMain, BlendMode: RhiBlendMode.Opaque),
            new(ShaderPassId.Transparent, PipelineVariantCache.TargetLayoutTransparent, BlendMode: RhiBlendMode.AlphaBlend),
            new(ShaderPassId.ShadowCaster, PipelineVariantCache.TargetLayoutShadowCaster)
        ]);
        ShaderSetTier mesh = new("mesh", ShaderCapabilityFlags.MeshShaders,
        [
            new(ShaderPassId.MeshletForward, PipelineVariantCache.TargetLayoutForwardMain,
                ShaderCapabilityFlags.MeshShaders, RhiBlendMode.Opaque)
        ]);
        ShaderSetExtraPipelineVariant extra = new(
            new PipelineVariantKey(
                shader.Id,
                ShaderPassId.Outline,
                PipelineVariantCache.TargetLayoutOutline,
                opaque.State,
                new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Unlit)));

        ShaderSet set = new(
            [shader],
            [transparent, opaque],
            [mesh, basic],
            extraPipelines: [extra]);
        IReadOnlyList<PipelineVariantKey> actual = set.EnumeratePipelineVariants();

        ShaderSet reversed = new(
            [shader],
            [opaque, transparent],
            [basic, mesh],
            extraPipelines: [extra]);
        Assert.Equal(actual, reversed.EnumeratePipelineVariants());
        Assert.Contains(actual, key => key.Pass == ShaderPassId.ForwardMain && key.State.BlendMode == RhiBlendMode.Opaque);
        Assert.Contains(actual, key => key.Pass == ShaderPassId.Transparent && key.State.BlendMode == RhiBlendMode.AlphaBlend);
        Assert.Contains(actual, key => key.Pass == ShaderPassId.ShadowCaster);
        Assert.Contains(actual, key => key.Pass == ShaderPassId.MeshletForward);
        Assert.Contains(actual, key => key.Pass == ShaderPassId.Outline);
        Assert.Contains(actual, key =>
            key.Pass == ShaderPassId.ForwardMain &&
            (key.Permutation.FeatureFlags & ShaderFeatureFlags.Instanced) == 0 &&
            (key.Permutation.FeatureFlags & ShaderFeatureFlags.Skinned) != 0);
    }

    [Fact]
    public void EnumeratePipelineVariants_UsesContentMaterialRenderStateAndHonorsTierRequirements()
    {
        ShaderAsset shader = CreateShader();
        AibouMaterial material = new()
        {
            Name = "glass",
            ShadingModel = MaterialShadingModel.MToon,
            BlendMode = MaterialBlendMode.Additive,
            CullMode = MaterialCullMode.Front,
            DoubleSided = true,
            AlphaCutoff = 0.5f
        };
        ShaderSetMaterial declared = ShaderSetMaterial.FromMaterial("glass", shader, material);
        ShaderSetMaterial fromTemplate = ShaderSetMaterial.FromTemplate(
            "template-glass",
            new Aibou.Rendering.Materials.MaterialTemplate("Test/Unlit", shader, ShadingModelId.Unlit),
            material);
        Assert.Equal(ShadingModelId.Unlit, fromTemplate.ShadingModel);
        ShaderSet set = new(
            [shader],
            [declared],
            [
                new ShaderSetTier("software", ShaderCapabilityFlags.None,
                [
                    new(ShaderPassId.ForwardMain, 0, ShaderCapabilityFlags.MeshShaders),
                    new(ShaderPassId.Transparent, 1, BlendMode: RhiBlendMode.Additive)
                ])
            ],
            extraPipelines:
            [
                new ShaderSetExtraPipelineVariant(
                    new PipelineVariantKey(shader.Id, ShaderPassId.Outline, 4, declared.State,
                        new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Pbr)),
                    ShaderCapabilityFlags.RayTracing)
            ]);

        PipelineVariantKey only = Assert.Single(set.EnumeratePipelineVariants());
        Assert.Equal(ShaderPassId.Transparent, only.Pass);
        Assert.Equal(RhiBlendMode.Additive, only.State.BlendMode);
        Assert.Equal(RhiCullMode.Front, only.State.CullMode);
        Assert.Equal(ShadingModelId.MToon, only.Permutation.ShadingModelId);
        Assert.True((only.Permutation.FeatureFlags & ShaderFeatureFlags.AlphaTest) != 0);
        Assert.True((only.Permutation.FeatureFlags & ShaderFeatureFlags.DoubleSided) != 0);

        MaterialShaderMapping runtimeMapping = MaterialShaderMapping.FromTemplate(
            material,
            new Aibou.Rendering.Materials.MaterialTemplate("Test/Unlit", shader, ShadingModelId.Unlit));
        Assert.Equal(fromTemplate.Features, runtimeMapping.Features);
        Assert.Equal(fromTemplate.ShadingModel, runtimeMapping.ShadingModel);
        Assert.Equal(fromTemplate.State, runtimeMapping.State);
    }

    [Fact]
    public void ForRenderer_UsesRendererOwnedBareGraphRequirementsAndBuiltInRequests()
    {
        ShaderAsset shader = CreateShader();
        var material = new AibouMaterial
        {
            Name = "surface",
            FeatureOverrides = ["MetalRoughMap"],
            BlendMode = MaterialBlendMode.AlphaBlend
        };
        RendererOptions options = new() { UseDefault3DPasses = false };
        ShaderSet set = ShaderSet.ForRenderer(
            [shader],
            [ShaderSetMaterial.FromMaterial("surface", shader, material)],
            options,
            [new RendererShaderTier("webgpu")],
            RhiShaderTarget.Wgsl);
        IShaderSourceProvider sources = new MemoryShaderSourceProvider(new Dictionary<string, string>());
        byte[] archiveBytes = ShaderSetCooker.Cook(
            set,
            "wgsl",
            RhiShaderTarget.Wgsl,
            sources,
            new PrecompiledWgslShaderCompiler());
        ShaderVariantArchive archive = ShaderVariantArchive.Open("wgsl", archiveBytes);

        Assert.Empty(set.EnumeratePipelineVariants());
        Assert.Contains(archive.VariantIdentities, identity => identity.Contains("AibouUiVS", StringComparison.Ordinal));
        Assert.Contains(archive.VariantIdentities, identity => identity.Contains("AibouSpriteVS", StringComparison.Ordinal));
        Assert.Contains(archive.VariantIdentities, identity => identity.Contains("AibouSpriteUIntPS", StringComparison.Ordinal));
    }

    [Fact]
    public void Cook_ProducesDeterministicArchiveForEnumeratedPipelineAndExtraRequests()
    {
        ShaderAsset shader = CreateShader();
        ShaderSetMaterial material = new(
            "surface",
            shader,
            ShaderFeatureFlags.None,
            ShadingModelId.Pbr,
            RenderStateKey.Create(RhiCullMode.Back, RhiBlendMode.Opaque, RhiDepthMode.ReadWriteLessEqual));
        ShaderSet set = new(
            [shader],
            [material],
            [new ShaderSetTier("desktop", ShaderCapabilityFlags.None,
            [
                new(ShaderPassId.ForwardMain, PipelineVariantCache.TargetLayoutForwardMain, BlendMode: RhiBlendMode.Opaque)
            ])],
            extraRequests:
            [
                new(new ShaderCompileRequest("extra", "@compute @workgroup_size(1) fn Extra() {}", "Extra", ShaderStage.Compute))
            ]);
        IShaderSourceProvider sources = new MemoryShaderSourceProvider(new Dictionary<string, string>
        {
            ["Hlsl/Forward.hlsl"] = "void MainVS() {} void MainPS() {}",
            ["Wgsl/Forward.wgsl"] = "@vertex fn MainVS() -> @builtin(position) vec4<f32> { return vec4<f32>(0.0); }\n@fragment fn MainPS() -> @location(0) vec4<f32> { return vec4<f32>(1.0); }"
        });

        byte[] first = ShaderSetCooker.Cook(set, "wgsl", RhiShaderTarget.Wgsl, sources, new PrecompiledWgslShaderCompiler());
        byte[] second = ShaderSetCooker.Cook(set, "wgsl", RhiShaderTarget.Wgsl, sources, new PrecompiledWgslShaderCompiler());

        Assert.Equal(first, second);
        ShaderVariantArchive.Open("wgsl", first);
    }

    private static ShaderAsset CreateShader()
    {
        ShaderAsset asset = new(
            1,
            "Test/Surface",
            ShaderFeatureFlags.Skinned | ShaderFeatureFlags.NormalMap | ShaderFeatureFlags.AlphaTest |
                ShaderFeatureFlags.DoubleSided | ShaderFeatureFlags.Instanced,
            ShadingModelId.Pbr);
        asset.SetPass(ShaderPassId.ForwardMain, new ShaderPassSource
        {
            HlslPath = "Hlsl/Forward.hlsl",
            WgslPath = "Wgsl/Forward.wgsl",
            VertexEntryPoint = "MainVS",
            PixelEntryPoint = "MainPS"
        });
        asset.SetPass(ShaderPassId.Transparent, new ShaderPassSource
        {
            HlslPath = "Hlsl/Forward.hlsl",
            WgslPath = "Wgsl/Forward.wgsl",
            VertexEntryPoint = "MainVS",
            PixelEntryPoint = "MainPS"
        });
        asset.SetPass(ShaderPassId.ShadowCaster, new ShaderPassSource
        {
            HlslPath = "Hlsl/Forward.hlsl",
            WgslPath = "Wgsl/Forward.wgsl",
            VertexEntryPoint = "MainVS",
            PixelEntryPoint = "MainPS"
        });
        asset.SetPass(ShaderPassId.MeshletForward, new ShaderPassSource
        {
            HlslPath = "Hlsl/Forward.hlsl",
            WgslPath = "Wgsl/Forward.wgsl",
            AmplificationEntryPoint = "MainAS",
            MeshEntryPoint = "MainMS",
            PixelEntryPoint = "MainPS"
        });
        asset.SetPass(ShaderPassId.Outline, new ShaderPassSource
        {
            HlslPath = "Hlsl/Forward.hlsl",
            WgslPath = "Wgsl/Forward.wgsl",
            VertexEntryPoint = "MainVS",
            PixelEntryPoint = "MainPS"
        });
        return asset;
    }

    private sealed class MemoryShaderSourceProvider(IReadOnlyDictionary<string, string> sources) : IShaderSourceProvider
    {
        public bool TryReadSource(string logicalPath, out string source) =>
            sources.TryGetValue(logicalPath, out source!);
    }
}
