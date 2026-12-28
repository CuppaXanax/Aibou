using Aibou.Content.Assets;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Sprites;
using Aibou.RHI;
using Aibou.RHI.WebGpu;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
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
            RenderStateKey.Create(RHICullMode.Back, RHIBlendMode.Opaque, RHIDepthMode.ReadWriteLessEqual));
        ShaderSetMaterial transparent = new(
            "transparent",
            shader,
            ShaderFeatureFlags.AlphaTest | ShaderFeatureFlags.DoubleSided,
            ShadingModelId.MToon,
            RenderStateKey.Create(RHICullMode.None, RHIBlendMode.AlphaBlend, RHIDepthMode.ReadOnlyLessEqual));
        ShaderSetTier basic = new("basic", ShaderCapabilityFlags.None,
        [
            new(ShaderPassId.ForwardMain, PipelineVariantCache.TargetLayoutForwardMain, BlendMode: RHIBlendMode.Opaque),
            new(ShaderPassId.Transparent, PipelineVariantCache.TargetLayoutTransparent, BlendMode: RHIBlendMode.AlphaBlend),
            new(ShaderPassId.ShadowCaster, PipelineVariantCache.TargetLayoutShadowCaster)
        ]);
        ShaderSetTier mesh = new("mesh", ShaderCapabilityFlags.MeshShaders,
        [
            new(ShaderPassId.MeshletForward, PipelineVariantCache.TargetLayoutForwardMain,
                ShaderCapabilityFlags.MeshShaders, RHIBlendMode.Opaque)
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
        Assert.Contains(actual, key => key.Pass == ShaderPassId.ForwardMain && key.State.BlendMode == RHIBlendMode.Opaque);
        Assert.Contains(actual, key => key.Pass == ShaderPassId.Transparent && key.State.BlendMode == RHIBlendMode.AlphaBlend);
        Assert.Contains(actual, key => key.Pass == ShaderPassId.ShadowCaster);
        Assert.Contains(actual, key => key.Pass == ShaderPassId.MeshletForward);
        Assert.Contains(actual, key => key.Pass == ShaderPassId.Outline);
        Assert.Contains(actual, key =>
            key.Pass == ShaderPassId.ForwardMain &&
            (key.Permutation.FeatureFlags & ShaderFeatureFlags.Instanced) == 0 &&
            (key.Permutation.FeatureFlags & ShaderFeatureFlags.Skinned) != 0);
    }

    [Fact]
    public void Cook_ReplaysNormalizedGeometryVariantsForEveryRuntimeDrawMode()
    {
        ShaderAsset shader = CreateShader();
        ShaderSetMaterial material = new(
            "surface",
            shader,
            ShaderFeatureFlags.AlphaTest | ShaderFeatureFlags.DoubleSided |
                ShaderFeatureFlags.NormalMap | ShaderFeatureFlags.Instanced,
            ShadingModelId.MToon,
            RenderStateKey.Create(RHICullMode.Back, RHIBlendMode.Opaque, RHIDepthMode.ReadWriteLessEqual));
        ShaderPassId[] passes =
        [
            ShaderPassId.ForwardMain,
            ShaderPassId.ShadowCaster,
            ShaderPassId.DepthPrePass,
            ShaderPassId.Outline
        ];
        (ShaderFeatureFlags DrawFeatures, bool PreSkinned)[] drawModes =
        [
            (ShaderFeatureFlags.None, false),
            (ShaderFeatureFlags.Skinned, false),
            (ShaderFeatureFlags.Morph, false),
            (ShaderFeatureFlags.Skinned | ShaderFeatureFlags.Morph, false),
            (ShaderFeatureFlags.None, true)
        ];
        ShaderSetPass[] cookedPasses =
        [
            new(ShaderPassId.ForwardMain, PipelineVariantCache.TargetLayoutForwardMain, BlendMode: RHIBlendMode.Opaque),
            new(ShaderPassId.ShadowCaster, PipelineVariantCache.TargetLayoutShadowCaster),
            new(ShaderPassId.DepthPrePass, PipelineVariantCache.TargetLayoutDepthPrePass),
            new(ShaderPassId.Outline, PipelineVariantCache.TargetLayoutOutline)
        ];
        ShaderSet set = new([shader], [material], [new ShaderSetTier("desktop", ShaderCapabilityFlags.None, cookedPasses)]);
        IReadOnlyList<PipelineVariantKey> enumerated = set.EnumeratePipelineVariants();
        List<PipelineVariantKey> runtimeKeys = [];
        foreach (ShaderPassId pass in passes)
        {
            List<PipelineVariantKey> passRuntimeKeys = [];
            foreach ((ShaderFeatureFlags drawFeatures, bool preSkinned) in drawModes)
            {
                ShaderFeatureFlags effectiveDrawFeatures = preSkinned ? ShaderFeatureFlags.None : drawFeatures;
                ShaderFeatureFlags runtimeFeatures = pass == ShaderPassId.Outline
                    ? (material.Features & ShaderFeatureFlags.AlphaTest) | effectiveDrawFeatures
                    : material.Features | effectiveDrawFeatures;
                ShaderPermutationKey permutation = ShaderPermutationKey.Normalize(
                    runtimeFeatures,
                    material.ShadingModel,
                    shader.SupportedFeatures,
                    pass);
                PipelineVariantKey key = new(
                    shader.Id,
                    pass,
                    cookedPasses.Single(cooked => cooked.Pass == pass).TargetLayoutId,
                    material.State,
                    permutation);
                Assert.Contains(key, enumerated);
                passRuntimeKeys.Add(key);
                runtimeKeys.Add(key);
            }
            Assert.Equal(passRuntimeKeys[0], passRuntimeKeys[^1]);
        }

        Assert.Equal(4 * 4, enumerated.Count);
        Assert.All(runtimeKeys.Where(key => key.Pass == ShaderPassId.Outline), key =>
            Assert.Equal(
                ShaderFeatureFlags.AlphaTest |
                    (key.Permutation.FeatureFlags & (ShaderFeatureFlags.Skinned | ShaderFeatureFlags.Morph)),
                key.Permutation.FeatureFlags));

        IShaderSourceProvider sources = CreatePassSources();
        byte[] bytes = ShaderSetCooker.Cook(
            set,
            "wgsl",
            RHIShaderTarget.Wgsl,
            sources,
            new PrecompiledWgslShaderCompiler());
        ShaderVariantArchive archive = ShaderVariantArchive.Open("wgsl", bytes);

        int expectedStageCount = enumerated
            .SelectMany(key => new[]
            {
                new ShaderVariantKey(key.ShaderId, key.Pass, ShaderStage.Vertex, key.Permutation),
                new ShaderVariantKey(key.ShaderId, key.Pass, ShaderStage.Pixel, key.Permutation)
            })
            .Distinct()
            .Count();
        Assert.Equal(expectedStageCount, archive.VariantIdentities.Count);

        ShaderVariantCache replay = new(
            archive,
            new ShaderPreprocessor(sources),
            sources,
            id => id == shader.Id ? shader : null,
            RHIShaderTarget.Wgsl);
        foreach (ShaderVariantKey key in enumerated.SelectMany(key => new[]
                 {
                     new ShaderVariantKey(key.ShaderId, key.Pass, ShaderStage.Vertex, key.Permutation),
                     new ShaderVariantKey(key.ShaderId, key.Pass, ShaderStage.Pixel, key.Permutation)
                 }).Distinct())
        {
            Assert.NotEmpty(replay.GetOrCompile(key));
        }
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
                    new(ShaderPassId.Transparent, 1, BlendMode: RHIBlendMode.Additive)
                ])
            ],
            extraPipelines:
            [
                new ShaderSetExtraPipelineVariant(
                    new PipelineVariantKey(shader.Id, ShaderPassId.Outline, 4, declared.State,
                        new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Pbr)),
                    ShaderCapabilityFlags.RayTracing)
            ]);

        PipelineVariantKey[] variants = set.EnumeratePipelineVariants().ToArray();
        Assert.Equal(4, variants.Length);
        PipelineVariantKey only = Assert.Single(variants, key =>
            (key.Permutation.FeatureFlags & (ShaderFeatureFlags.Skinned | ShaderFeatureFlags.Morph)) == 0);
        Assert.Equal(ShaderPassId.Transparent, only.Pass);
        Assert.Equal(RHIBlendMode.Additive, only.State.BlendMode);
        Assert.Equal(RHICullMode.Front, only.State.CullMode);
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
        RendererOptions options = new RendererOptions { UseDefault3DPasses = false }.AddSprites();
        ShaderSet set = ShaderSet.ForRenderer(
            [shader],
            [ShaderSetMaterial.FromMaterial("surface", shader, material)],
            options,
            [new RendererShaderTier("webgpu")],
            RHIShaderTarget.Wgsl);
        IShaderSourceProvider sources = new MemoryShaderSourceProvider(new Dictionary<string, string>());
        byte[] archiveBytes = ShaderSetCooker.Cook(
            set,
            "wgsl",
            RHIShaderTarget.Wgsl,
            sources,
            new PrecompiledWgslShaderCompiler());
        ShaderVariantArchive archive = ShaderVariantArchive.Open("wgsl", archiveBytes);

        Assert.Empty(set.EnumeratePipelineVariants());
        foreach (var request in UiOverlayShaders.Requests(RHIShaderTarget.Wgsl).Concat(
            RendererShaderRequirements.Create(
                options, new RendererShaderTier("webgpu"), RHIShaderTarget.Wgsl).BuiltInRequests))
        {
            Assert.NotEmpty(archive.Compile(request).Bytecode);
        }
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
            RenderStateKey.Create(RHICullMode.Back, RHIBlendMode.Opaque, RHIDepthMode.ReadWriteLessEqual));
        ShaderSet set = new(
            [shader],
            [material],
            [new ShaderSetTier("desktop", ShaderCapabilityFlags.None,
            [
                new(ShaderPassId.ForwardMain, PipelineVariantCache.TargetLayoutForwardMain, BlendMode: RHIBlendMode.Opaque)
            ])],
            extraRequests:
            [
                new(new ShaderCompileRequest("extra", "@compute @workgroup_size(1) fn Extra() {}", "Extra", ShaderStage.Compute))
            ]);
        IShaderSourceProvider sources = new MemoryShaderSourceProvider(new Dictionary<string, string>
        {
            ["Hlsl/Passes/Forward.hlsl"] = "void MainVS() {} void MainPS() {}",
            ["Wgsl/Passes/Forward.wgsl"] = "@vertex fn MainVS() -> @builtin(position) vec4<f32> { return vec4<f32>(0.0); }\n@fragment fn MainPS() -> @location(0) vec4<f32> { return vec4<f32>(1.0); }"
        });

        byte[] first = ShaderSetCooker.Cook(set, "wgsl", RHIShaderTarget.Wgsl, sources, new PrecompiledWgslShaderCompiler());
        byte[] second = ShaderSetCooker.Cook(set, "wgsl", RHIShaderTarget.Wgsl, sources, new PrecompiledWgslShaderCompiler());

        Assert.Equal(first, second);
        ShaderVariantArchive.Open("wgsl", first);
    }

    [Fact]
    public void Cook_GeneratedModuleEntryUsesTargetArtifactAndRuntimeArchiveIdentity()
    {
        const string source = "@compute @workgroup_size(1) fn Extra() {}";
        GeneratedShaderModule module = CreateContractModule(
            "TestGenerated",
            [new GeneratedShaderArtifact(ShaderLanguage.Wgsl, source, "Shaders/TestGenerated.wgsl")],
            [new GeneratedShaderEntry("Extra", ShaderStageKind.Compute)]);
        IReadOnlyDictionary<string, string> defines = new Dictionary<string, string> { ["MODE"] = "test" };
        ShaderSet set = new(
            [],
            [],
            [new ShaderSetTier("webgpu", ShaderCapabilityFlags.None, [])],
            extraGeneratedShaderEntries:
            [
                new ShaderSetExtraGeneratedShaderEntry(
                    module,
                    "Extra",
                    RequestName: "TestGeneratedRequest",
                    Defines: defines)
            ]);

        byte[] bytes = ShaderSetCooker.Cook(
            set,
            "wgsl",
            RHIShaderTarget.Wgsl,
            new MemoryShaderSourceProvider(new Dictionary<string, string>()),
            new PrecompiledWgslShaderCompiler());
        ShaderVariantArchive archive = ShaderVariantArchive.Open("wgsl", bytes);

        ShaderCompileResult result = archive.Compile(module.CreateShaderCompileRequest(
            RHIShaderTarget.Wgsl, EntryReference(module, "Extra"), "OtherDebugLabel", defines));
        Assert.NotEmpty(result.Bytecode);
        Assert.Single(archive.VariantIdentities);
    }

    [Fact]
    public void Cook_GeneratedModuleEntryRejectsUnavailableTargetArtifact()
    {
        GeneratedShaderModule module = CreateContractModule(
            "HlslOnly",
            [new GeneratedShaderArtifact(ShaderLanguage.Hlsl, "void Extra() {}", "Shaders/HlslOnly.hlsl")],
            [new GeneratedShaderEntry("Extra", ShaderStageKind.Compute)]);
        ShaderSet set = new(
            [],
            [],
            [new ShaderSetTier("webgpu", ShaderCapabilityFlags.None, [])],
            extraGeneratedShaderEntries: [new ShaderSetExtraGeneratedShaderEntry(module, "Extra")]);

        NotSupportedException error = Assert.Throws<NotSupportedException>(() =>
            ShaderSetCooker.Cook(
                set,
                "wgsl",
                RHIShaderTarget.Wgsl,
                new MemoryShaderSourceProvider(new Dictionary<string, string>()),
                new PrecompiledWgslShaderCompiler()));

        Assert.Contains("no compatible Wgsl implementation", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Cook_GeneratedModuleEntryRequiresDeclaredFeatureCapabilities()
    {
        GeneratedShaderModule module = CreateContractModule(
            "BindlessModule",
            [new GeneratedShaderArtifact(ShaderLanguage.Wgsl, "@compute @workgroup_size(1) fn Extra() {}", "Shaders/BindlessModule.wgsl")],
            [new GeneratedShaderEntry("Extra", ShaderStageKind.Compute)],
            ShaderFeature.BindlessResources);
        ShaderSet set = new(
            [],
            [],
            [new ShaderSetTier("webgpu", ShaderCapabilityFlags.None, [])],
            extraGeneratedShaderEntries: [new ShaderSetExtraGeneratedShaderEntry(module, "Extra")],
            extraRequests:
            [
                new(new ShaderCompileRequest("KeepAlive", "@compute @workgroup_size(1) fn KeepAlive() {}", "KeepAlive", ShaderStage.Compute))
            ]);

        byte[] bytes = ShaderSetCooker.Cook(
            set,
            "wgsl",
            RHIShaderTarget.Wgsl,
            new MemoryShaderSourceProvider(new Dictionary<string, string>()),
            new PrecompiledWgslShaderCompiler());
        ShaderVariantArchive archive = ShaderVariantArchive.Open("wgsl", bytes);

        Assert.Single(archive.VariantIdentities);
        Assert.NotEmpty(archive.Compile(new ShaderCompileRequest(
            "KeepAlive", "@compute @workgroup_size(1) fn KeepAlive() {}", "KeepAlive", ShaderStage.Compute)).Bytecode);

        ShaderSet sm66Set = new(
            [],
            [],
            [new ShaderSetTier("sm66", ShaderCapabilityFlags.ShaderModel66, [])],
            extraGeneratedShaderEntries: [new ShaderSetExtraGeneratedShaderEntry(module, "Extra")]);
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => ShaderSetCooker.Cook(
            sm66Set,
            "wgsl",
            RHIShaderTarget.Wgsl,
            new MemoryShaderSourceProvider(new Dictionary<string, string>()),
            new PrecompiledWgslShaderCompiler()));
        Assert.Contains(nameof(ShaderFeature.BindlessResources), error.Message, StringComparison.Ordinal);
    }

    private static GeneratedShaderModule CreateContractModule(
        string name,
        IReadOnlyList<GeneratedShaderArtifact> artifacts,
        IReadOnlyList<GeneratedShaderEntry> entries,
        ShaderFeature requiredFeatures = ShaderFeature.None)
    {
        string contractId = Guid.NewGuid().ToString("D");
        GeneratedShaderEntry[] identifiedEntries = entries
            .Select(entry => entry with { AssetId = Guid.NewGuid().ToString("D") })
            .ToArray();
        ShaderContractEntry[] descriptors = identifiedEntries
            .Select(entry => new ShaderContractEntry(
                entry.AssetId,
                entry.Name,
                (ShaderContractStage)entry.Stage,
                new ShaderStageSignature(),
                (uint)entry.RequiredFeatures,
                entry.ThreadGroupSizeX,
                entry.ThreadGroupSizeY,
                entry.ThreadGroupSizeZ,
                fallbackEntryId: entry.FallbackEntryId))
            .ToArray();
        var contract = new ShaderContract(
            contractId, name, ShaderContractKind.Program, descriptors, requiredFeatures: (uint)requiredFeatures);
        string[] entryIds = identifiedEntries.Select(entry => entry.AssetId).ToArray();
        GeneratedShaderArtifact[] linkedArtifacts = artifacts
            .Select(artifact => new GeneratedShaderArtifact(
                artifact.Language,
                artifact.Source,
                artifact.LogicalPath,
                artifact.Profile,
                artifact.Bindings,
                artifact.Fingerprint,
                entryIds))
            .ToArray();
        return new GeneratedShaderModule(name, linkedArtifacts, identifiedEntries, requiredFeatures, contract);
    }

    private static ShaderEntryReference EntryReference(GeneratedShaderModule module, string entryName)
    {
        GeneratedShaderEntry entry = module.Entries.Single(candidate => candidate.Name == entryName);
        return new ShaderEntryReference(Guid.Parse(module.Contract!.AssetId), Guid.Parse(entry.AssetId), entry.Stage);
    }

    private static ShaderAsset CreateShader()
    {
        ShaderAsset asset = new(
            1,
            "Test/Surface",
            ShaderFeatureFlags.Skinned | ShaderFeatureFlags.Morph | ShaderFeatureFlags.NormalMap | ShaderFeatureFlags.AlphaTest |
                ShaderFeatureFlags.DoubleSided | ShaderFeatureFlags.Instanced,
            ShadingModelId.Pbr);
        asset.AssignPass(ShaderPassId.ForwardMain, new ShaderPassSource
        {
            LogicalPath = "Passes/Forward",
            VertexEntryPoint = "MainVS",
            PixelEntryPoint = "MainPS"
        });
        asset.AssignPass(ShaderPassId.Transparent, new ShaderPassSource
        {
            LogicalPath = "Passes/Forward",
            VertexEntryPoint = "MainVS",
            PixelEntryPoint = "MainPS"
        });
        asset.AssignPass(ShaderPassId.ShadowCaster, new ShaderPassSource
        {
            LogicalPath = "Passes/Forward",
            VertexEntryPoint = "MainVS",
            PixelEntryPoint = "MainPS"
        });
        asset.AssignPass(ShaderPassId.DepthPrePass, new ShaderPassSource
        {
            LogicalPath = "Passes/Forward",
            VertexEntryPoint = "MainVS",
            PixelEntryPoint = "MainPS"
        });
        asset.AssignPass(ShaderPassId.MeshletForward, new ShaderPassSource
        {
            LogicalPath = "Passes/Forward",
            RequiredFeatures = ShaderFeature.MeshShaders,
            AmplificationEntryPoint = "MainAS",
            MeshEntryPoint = "MainMS",
            PixelEntryPoint = "MainPS"
        });
        asset.AssignPass(ShaderPassId.Outline, new ShaderPassSource
        {
            LogicalPath = "Passes/Forward",
            VertexEntryPoint = "MainVS",
            PixelEntryPoint = "MainPS"
        });
        return asset;
    }

    private static IShaderSourceProvider CreatePassSources() =>
        new MemoryShaderSourceProvider(new Dictionary<string, string>
        {
            ["Wgsl/Passes/Forward.wgsl"] =
                "@vertex fn MainVS() -> @builtin(position) vec4<f32> { return vec4<f32>(0.0); }\n" +
                "@fragment fn MainPS() -> @location(0) vec4<f32> { return vec4<f32>(1.0); }"
        });

    private sealed class MemoryShaderSourceProvider(IReadOnlyDictionary<string, string> sources) : IShaderSourceProvider
    {
        public bool TryReadSource(string logicalPath, out string source) =>
            sources.TryGetValue(logicalPath, out source!);
    }
}
