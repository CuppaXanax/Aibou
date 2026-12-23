using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ShaderProgramLinkerTests
{
    [Fact]
    public void ResolveStages_UsesAlphaTestOnlyForShadowPixelStage()
    {
        ShaderPassSource pass = new()
        {
            LogicalPath = "Passes/Shadow",
            VertexEntryPoint = "ShadowVS",
            PixelEntryPoint = "ShadowAlphaPS"
        };
        ShaderPermutationKey opaque = new(ShaderFeatureFlags.None, ShadingModelId.Pbr);
        ShaderPermutationKey alphaTest = new(ShaderFeatureFlags.AlphaTest, ShadingModelId.Pbr);

        Assert.Equal(
            [(ShaderStage.Vertex, "ShadowVS")],
            ShaderProgramLinker.ResolveStages(ShaderPassId.ShadowCaster, pass, in opaque)
                .Select(static request => (request.Stage, request.EntryPoint)));
        Assert.Equal(
            [(ShaderStage.Vertex, "ShadowVS"), (ShaderStage.Pixel, "ShadowAlphaPS")],
            ShaderProgramLinker.ResolveStages(ShaderPassId.ShadowCaster, pass, in alphaTest)
                .Select(static request => (request.Stage, request.EntryPoint)));
    }

    [Fact]
    public void ResolveStages_UsesMeshCompositionAndOmitsAbsentOptionalStages()
    {
        ShaderPassSource pass = new()
        {
            LogicalPath = "Passes/Mesh",
            PipelineKind = RhiPipelineKind.Mesh,
            MeshEntryPoint = "MeshMain",
            AmplificationEntryPoint = null,
            PixelEntryPoint = ""
        };
        ShaderPermutationKey permutation = new(ShaderFeatureFlags.None, ShadingModelId.Unlit);

        ShaderStageRequest stage = Assert.Single(
            ShaderProgramLinker.ResolveStages(ShaderPassId.MeshletForward, pass, in permutation));

        Assert.Equal(ShaderStage.Mesh, stage.Stage);
        Assert.Equal("MeshMain", stage.EntryPoint);
    }

    [Fact]
    public void ResolveStages_RejectsMissingRequiredMeshEntry()
    {
        ShaderPassSource pass = new()
        {
            LogicalPath = "Passes/Mesh",
            PipelineKind = RhiPipelineKind.Mesh,
            MeshEntryPoint = ""
        };
        ShaderPermutationKey permutation = new(ShaderFeatureFlags.None, ShadingModelId.Unlit);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            ShaderProgramLinker.ResolveStages(ShaderPassId.MeshletForward, pass, in permutation));

        Assert.Contains("Mesh", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolveStages_RejectsComputeCompositionForGraphicsPass()
    {
        ShaderPassSource pass = new()
        {
            LogicalPath = "Passes/Compute",
            PipelineKind = RhiPipelineKind.Compute
        };
        ShaderPermutationKey permutation = new(ShaderFeatureFlags.None, ShadingModelId.Unlit);

        Assert.Throws<NotSupportedException>(() =>
            ShaderProgramLinker.ResolveStages(ShaderPassId.ForwardMain, pass, in permutation));
    }

    [Fact]
    public void ResolveStages_RejectsAlphaTestShadowWithoutPixelEntry()
    {
        ShaderPassSource pass = new()
        {
            LogicalPath = "Passes/Shadow",
            VertexEntryPoint = "ShadowVS",
            PixelEntryPoint = ""
        };
        ShaderPermutationKey permutation = new(ShaderFeatureFlags.AlphaTest, ShadingModelId.Pbr);

        Assert.Throws<InvalidOperationException>(() =>
            ShaderProgramLinker.ResolveStages(ShaderPassId.ShadowCaster, pass, in permutation));
    }

    [Fact]
    public void CompileFresh_RejectsMissingDeclaredWgslSurfaceInsteadOfUsingStandardSurface()
    {
        ShaderAsset asset = new(1, "Test/Custom", ShaderFeatureFlags.None, ShadingModelId.Unlit, "Surfaces/Custom");
        asset.AssignPass(ShaderPassId.ForwardMain, new ShaderPassSource
        {
            LogicalPath = "Passes/Forward",
            PixelEntryPoint = ""
        });
        InMemoryShaderSourceProvider sources = new();
        sources.SetSource("Wgsl/Passes/Forward.wgsl", "#include <AibouSurface>\n@vertex fn MainVS() {}");
        sources.SetSource(
            ShaderLibrary.ResolveSurfacePath(ShaderLibrary.StandardTemplateName, wgsl: true),
            "const standardSurface = 1;");
        var compiler = new RecordingCompiler();
        var cache = new ShaderVariantCache(
            compiler,
            new ShaderPreprocessor(sources),
            sources,
            id => id == asset.Id ? asset : null,
            RhiShaderTarget.Wgsl);
        ShaderVariantKey key = new(
            asset.Id,
            ShaderPassId.ForwardMain,
            ShaderStage.Vertex,
            new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Unlit));

        Assert.Throws<FileNotFoundException>(() => cache.CompileFresh(key));
        Assert.Empty(compiler.Requests);
    }

    [Fact]
    public void ResolveMinimumProfile_UsesStageAndRequiredFeatures()
    {
        Assert.Equal(
            "6_5",
            ShaderProgramLinker.ResolveMinimumProfile(
                RhiShaderTarget.Hlsl6_6,
                ShaderStage.Mesh,
                ShaderFeature.None));
        Assert.Equal(
            "wgsl",
            ShaderProgramLinker.ResolveMinimumProfile(
                RhiShaderTarget.Wgsl,
                ShaderStage.Vertex,
                ShaderFeature.None));
    }

    [Fact]
    public void CompileFresh_UsesLinkedMinimumProfile()
    {
        ShaderAsset asset = new(1, "Test/Profile", ShaderFeatureFlags.None, ShadingModelId.Unlit);
        asset.AssignPass(ShaderPassId.ForwardMain, new ShaderPassSource
        {
            LogicalPath = "Passes/Profile",
            PixelEntryPoint = "",
            RequiredFeatures = ShaderFeature.MeshShaders
        });
        InMemoryShaderSourceProvider sources = new();
        sources.SetSource("Hlsl/Passes/Profile.hlsl", "void MainVS() {}");
        var compiler = new RecordingCompiler();
        var cache = new ShaderVariantCache(
            compiler,
            new ShaderPreprocessor(sources),
            sources,
            id => id == asset.Id ? asset : null,
            RhiShaderTarget.Hlsl6_6);
        ShaderVariantKey key = new(
            asset.Id,
            ShaderPassId.ForwardMain,
            ShaderStage.Vertex,
            new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Unlit));

        _ = cache.CompileFresh(key);

        Assert.Equal("6_5", Assert.Single(compiler.Requests).TargetProfile);
    }

    [Fact]
    public void CompileFresh_UsesVersionedTypedMaterialProgramKey()
    {
        Guid contractId = Guid.Parse("11111111-1111-4111-8111-111111111111");
        Guid vertexId = Guid.Parse("22222222-2222-4222-8222-222222222222");
        Guid pixelId = Guid.Parse("33333333-3333-4333-8333-333333333333");
        Guid programId = Guid.Parse("44444444-4444-4444-8444-444444444444");
        Guid resourceId = Guid.Parse("55555555-5555-4555-8555-555555555555");
        var contract = new ShaderContract(
            contractId.ToString("D"),
            "MaterialPass",
            ShaderContractKind.Template,
            entries:
            [
                new ShaderContractEntry(vertexId.ToString("D"), "VertexMain", ShaderContractStage.Vertex,
                    new ShaderStageSignature(), resourceIds: [resourceId.ToString("D")]),
                new ShaderContractEntry(pixelId.ToString("D"), "PixelMain", ShaderContractStage.Pixel,
                    new ShaderStageSignature())
            ],
            resources:
            [
                new ShaderResourceDescriptor(resourceId.ToString("D"), "Camera", ShaderResourceKind.UniformBuffer,
                    ShaderResourceAccess.ReadOnly, "Camera", group: 0, binding: 0)
            ],
            programs:
            [
                new ShaderProgramDescriptor(programId.ToString("D"), "SurfacePass", ShaderProgramKind.Graphics,
                    [vertexId.ToString("D"), pixelId.ToString("D")])
            ],
            logicalPath: "Passes/Material");
        var module = new GeneratedShaderModule(
            "MaterialPass",
            [
                new GeneratedShaderArtifact(ShaderLanguage.Hlsl, "vertex source", "Material.hlsl",
                    fingerprint: "sha256:" + new string('a', 64), entryIds: [vertexId.ToString("D")]),
                new GeneratedShaderArtifact(ShaderLanguage.Hlsl, "pixel source", "Material.hlsl",
                    fingerprint: "sha256:" + new string('b', 64), entryIds: [pixelId.ToString("D")])
            ],
            [
                new GeneratedShaderEntry("VertexMain", ShaderStageKind.Vertex, AssetId: vertexId.ToString("D")),
                new GeneratedShaderEntry("PixelMain", ShaderStageKind.Pixel, AssetId: pixelId.ToString("D"))
            ],
            ShaderFeature.None,
            contract);
        ShaderProgramReference program = new(contractId, programId);
        ShaderAsset asset = new(1, "Test/Material", ShaderFeatureFlags.None, ShadingModelId.Unlit);
        asset.SetPass(ShaderPassId.ForwardMain, module, program);
        InMemoryShaderSourceProvider sources = new();
        sources.SetSource("Hlsl/Passes/Material.hlsl", "void VertexMain() {}");
        var compiler = new RecordingCompiler();
        var cache = new ShaderVariantCache(
            compiler,
            new ShaderPreprocessor(sources),
            sources,
            id => id == asset.Id ? asset : null,
            RhiShaderTarget.Hlsl6_6);
        ShaderVariantKey key = new(
            asset.Id,
            ShaderPassId.ForwardMain,
            ShaderStage.Vertex,
            new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Unlit));

        _ = cache.CompileFresh(key);

        ShaderProgramKey programKey = Assert.IsType<ShaderProgramKey>(Assert.Single(compiler.Requests).ProgramKey);
        Assert.Equal($"{contractId:D}:{programId:D}", programKey.ProgramIdentity);
        Assert.Equal("features=00000000;shading=02", programKey.NormalizedChoices);
        Assert.Equal("HLSL", programKey.Target);
        Assert.Equal("6_0", programKey.TargetProfile);
        Assert.Equal(contract.SchemaVersion, programKey.SchemaVersion);
        Assert.Equal(64, programKey.LayoutFingerprint.Length);
        Assert.Equal(64, programKey.DependencyFingerprint.Length);
    }

    private sealed class RecordingCompiler : IShaderCompiler
    {
        public List<ShaderCompileRequest> Requests { get; } = [];

        public ShaderCompileResult Compile(ShaderCompileRequest request)
        {
            Requests.Add(request);
            return new ShaderCompileResult([1], request.Name, FromCache: false);
        }
    }
}
