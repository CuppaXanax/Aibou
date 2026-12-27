using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.WebGpu;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Xunit;

namespace Aibou.UnitTests;

public sealed class TypedShaderRenderingTests
{
    [Fact]
    public void BuiltInLightingPrograms_ResolveSharedVertexThroughDeclaredTypedPairs()
    {
        IReadOnlyList<ShaderCompileRequest> sky = BuiltInShaders.Lighting.CreateGraphicsProgramRequests(
            RHIShaderTarget.Hlsl6_6, BuiltInShaders.LightingPrograms.Sky);
        IReadOnlyList<ShaderCompileRequest> gtao = BuiltInShaders.Lighting.CreateGraphicsProgramRequests(
            RHIShaderTarget.Hlsl6_6, BuiltInShaders.LightingPrograms.Gtao);

        Assert.Equal(["LightingVS", "SkyPS"], sky.Select(static request => request.EntryPoint));
        Assert.Equal(["LightingVS", "GtaoPS"], gtao.Select(static request => request.EntryPoint));
        Assert.Equal(sky[0].Source, gtao[0].Source);
    }

    [Fact]
    public void CompileGraphicsProgram_UsesTypedCompositionAndCreatesPipeline()
    {
        using WebGpuRHIDevice device = CreateDevice();
        (GeneratedShaderModule module, ShaderProgramReference program) = CreateTypedModule();
        var compiler = new RecordingCompiler();

        CompiledGraphicsShaderProgram compiled = module.CompileGraphicsProgram(device, compiler, program);

        Assert.Equal("VertexMain", compiled.VertexEntryPoint);
        Assert.Equal("PixelMain", compiled.PixelEntryPoint);
        Assert.Equal(["VertexMain", "PixelMain"], compiler.Requests.Select(static request => request.EntryPoint));
        Assert.All(compiler.Requests, static request => Assert.Equal("wgsl", request.TargetProfile));

        RHIPipelineHandle pipeline = ShaderPipelineFactory.CreateGraphics(
            device,
            compiler,
            module,
            program,
            desc => desc with
            {
                ColorTargetFormats = [RHIFormat.R8G8B8A8_UNorm],
                DepthMode = RHIDepthMode.Disabled,
                CullMode = RHICullMode.None
            });
        Assert.True(pipeline.IsValid);
        device.DestroyPipeline(pipeline);
    }

    [Fact]
    public void TypedProgramAndEntryReferences_RejectForeignContractsAndInvalidStages()
    {
        using WebGpuRHIDevice device = CreateDevice();
        (GeneratedShaderModule module, ShaderProgramReference program) = CreateTypedModule();
        Guid pixelId = Guid.Parse(Assert.Single(module.Contract!.Entries, entry => entry.Stage == ShaderContractStage.Pixel).AssetId);

        Assert.Throws<InvalidOperationException>(() =>
            module.CompileGraphicsProgram(device, new RecordingCompiler(),
                new ShaderProgramReference(Guid.NewGuid(), program.ProgramId)));
        Assert.Throws<InvalidOperationException>(() =>
            module.CreateShaderCompileRequest(device,
                new ShaderEntryReference(program.ContractAssetId, pixelId, ShaderStageKind.Vertex)));
    }

    [Fact]
    public void MaterialTemplate_ResolvesTypedSurfaceAndClonesWithTypedPass()
    {
        (GeneratedShaderModule module, ShaderProgramReference program) = CreateTypedModule();
        var shader = new ShaderAsset(1, "Game/Typed", ShaderFeatureFlags.None, ShadingModelId.Unlit);
        var resolver = new TestSurfaceResolver(shader);
        var surface = new ShaderSurfaceReference(program.ContractAssetId, Guid.NewGuid());

        MaterialTemplate template = MaterialTemplate.From(surface, resolver);
        MaterialTemplate withPass = template.WithPass(ShaderPassId.ForwardMain, module, program);

        Assert.Equal(surface, template.Surface);
        Assert.Same(shader, template.Shader);
        Assert.NotSame(template.Shader, withPass.Shader);
        ShaderPassSource pass = Assert.IsType<ShaderPassSource>(withPass.Shader.GetPass(ShaderPassId.ForwardMain));
        Assert.Equal("Passes/Typed", pass.LogicalPath);
        Assert.Equal("VertexMain", pass.VertexEntryPoint);
        Assert.Equal("PixelMain", pass.PixelEntryPoint);
        Assert.Equal(program, withPass.Shader.GetProgramReference(ShaderPassId.ForwardMain));
        Assert.Null(template.Shader.GetPass(ShaderPassId.ForwardMain));
    }

    [Fact]
    public void MaterialTemplate_AppliesOnlyADeclaredTypedSurfacePassOverride()
    {
        Guid contractId = Guid.Parse("11111111-1111-4111-8111-111111111111");
        Guid programId = Guid.Parse("44444444-4444-4444-8444-444444444444");
        Guid surfaceId = Guid.Parse("55555555-5555-4555-8555-555555555555");
        var surfaceDescriptor = new ShaderSurfaceDescriptor(
            surfaceId.ToString("D"),
            "Paint",
            family: ShaderSurfaceFamily.Standard,
            passes: [new ShaderSurfacePassDescriptor(ShaderSurfacePass.Outline, programId.ToString("D"), "Passes/Outline")]);
        (GeneratedShaderModule module, ShaderProgramReference program) = CreateTypedModule(surfaces: [surfaceDescriptor]);
        var surface = new ShaderSurfaceReference(contractId, surfaceId);
        var shader = new ShaderAsset(1, "Game/Paint", ShaderFeatureFlags.None, ShadingModelId.Unlit);
        MaterialTemplate template = MaterialTemplate.From(surface, new TestSurfaceResolver(shader));

        MaterialTemplate withPass = template.WithPass(
            new ShaderSurfacePassReference(surface, ShaderSurfacePass.Outline, program),
            module);

        Assert.Null(template.Shader.GetPass(ShaderPassId.Outline));
        Assert.Equal("Passes/Outline", withPass.Shader.GetPass(ShaderPassId.Outline)!.LogicalPath);
        Assert.Equal(program, withPass.Shader.GetProgramReference(ShaderPassId.Outline));
        Assert.Throws<InvalidOperationException>(() =>
            template.WithPass(
                new ShaderSurfacePassReference(surface, ShaderSurfacePass.ForwardMain, program),
                module));
        Assert.Throws<InvalidOperationException>(() =>
            template.WithPass(
                new ShaderSurfacePassReference(
                    surface,
                    ShaderSurfacePass.Outline,
                    new ShaderProgramReference(contractId, Guid.NewGuid())),
                module));
    }

    [Fact]
    public void GeneratedProgram_UsesArtifactPathWhenContractHasNoExplicitLogicalPath()
    {
        (GeneratedShaderModule module, ShaderProgramReference program) = CreateTypedModule(logicalPath: null);

        ShaderPassSource source = ShaderProgramContractResolver.CreatePassSource(module, program);

        Assert.Equal("Typed", source.LogicalPath);
    }

    [Fact]
    public void Layout_UsesReachableStagesAndCompiledRegistersOnly()
    {
        var shared = new ShaderResourceDescriptor(Guid.NewGuid().ToString("D"), "Shared", ShaderResourceKind.ConstantBuffer,
            ShaderResourceAccess.ReadOnly, "Pose", group: 1, binding: 4, register: 0, space: 2, byteSize: 160);
        var texture = new ShaderResourceDescriptor(Guid.NewGuid().ToString("D"), "Albedo", ShaderResourceKind.Texture,
            ShaderResourceAccess.ReadOnly, "Float4", binding: 2, sampleType: ShaderResourceSampleType.Float);
        var unused = new ShaderResourceDescriptor(Guid.NewGuid().ToString("D"), "Other", ShaderResourceKind.Texture,
            ShaderResourceAccess.ReadOnly, "Float4", binding: 2);
        var (module, program) = CreateTypedModule([shared, texture, unused], [shared.AssetId], [shared.AssetId, texture.AssetId]);
        RHIShaderLayout layout = module.CreateShaderLayout(program);

        Assert.Equal(2, layout.Bindings.Count);
        Assert.Equal(new RHIShaderBinding(1, 4, RHIBindingKind.UniformBuffer, RHIBindingVisibility.AllGraphics,
            Register: 0, Space: 2, ByteSize: 160), layout.GetBinding(1, 4));
        Assert.Equal(RHIBindingVisibility.Fragment, layout.GetBinding(0, 2).Visibility);
        Assert.Equal(RHIBindingSampleType.Float, layout.ToBindGroupLayout()[0].SampleType);
    }

    [Fact]
    public void Layout_PreservesWritableTextureFormatAndAccess()
    {
        var image = new ShaderResourceDescriptor(Guid.NewGuid().ToString("D"), "Output", ShaderResourceKind.StorageTexture,
            ShaderResourceAccess.ReadWrite, "Float4", format: "rgba16float");
        var (module, program) = CreateTypedModule([image], [], [image.AssetId]);
        var binding = Assert.Single(module.CreateShaderLayout(program).Bindings);
        Assert.Equal(RHIBindingKind.StorageTexture2D, binding.Kind);
        Assert.Equal(RHIFormat.R16G16B16A16_Float, binding.StorageFormat);
        Assert.True(binding.StorageReadWrite);
    }

    [Fact]
    public void Layout_RejectsInvalidVisibilityAndResourceAccess()
    {
        var texture = new ShaderResourceDescriptor(Guid.NewGuid().ToString("D"), "Texture", ShaderResourceKind.Texture,
            ShaderResourceAccess.ReadOnly, "Float4", visibility: ShaderContractStageMask.Vertex);
        var (module, program) = CreateTypedModule([texture], [], [texture.AssetId]);
        Assert.Throws<InvalidOperationException>(() => module.CreateShaderLayout(program));

        var invalid = new ShaderResourceDescriptor(Guid.NewGuid().ToString("D"), "Sampler", ShaderResourceKind.Sampler,
            ShaderResourceAccess.WriteOnly, "Sampler");
        var (other, pass) = CreateTypedModule([invalid], [], [invalid.AssetId]);
        Assert.Throws<NotSupportedException>(() => other.CreateShaderLayout(pass));
    }

    [Fact]
    public void Layout_RejectsLogicalAndNativeAliasesBeforePipelineCreation()
    {
        var texture = new RHIShaderBinding(0, 1, RHIBindingKind.Texture2D, RHIBindingVisibility.Fragment);
        Assert.Throws<ArgumentException>(() => new RHIShaderLayout(texture, texture with { Register = 1 }));
        Assert.Throws<ArgumentException>(() => new RHIShaderLayout(texture,
            texture with { Group = 1, Kind = RHIBindingKind.ReadOnlyStorageBuffer }));
        Assert.Throws<ArgumentException>(() => new RHIShaderLayout(texture with { HasDynamicOffset = true }));
        Assert.Throws<ArgumentException>(() => new RHIShaderLayout(texture with { SamplerType = RHIBindingSamplerType.Filtering }));
        Assert.Throws<ArgumentException>(() => new RHIShaderLayout(texture with { Visibility = RHIBindingVisibility.None }));
        Assert.Throws<ArgumentException>(() => new RHIShaderLayout(texture with { Kind = RHIBindingKind.UniformBuffer, ByteSize = 7 }));
    }

    private static (GeneratedShaderModule Module, ShaderProgramReference Program) CreateTypedModule(
        ShaderResourceDescriptor[]? resources = null,
        string[]? vertexResources = null,
        string[]? pixelResources = null,
        ShaderSurfaceDescriptor[]? surfaces = null,
        string? logicalPath = "Passes/Typed")
    {
        Guid contractId = Guid.Parse("11111111-1111-4111-8111-111111111111");
        Guid vertexId = Guid.Parse("22222222-2222-4222-8222-222222222222");
        Guid pixelId = Guid.Parse("33333333-3333-4333-8333-333333333333");
        Guid programId = Guid.Parse("44444444-4444-4444-8444-444444444444");
        var contract = new ShaderContract(
            contractId.ToString("D"),
            "Typed",
            ShaderContractKind.Template,
            entries:
            [
                new ShaderContractEntry(vertexId.ToString("D"), "VertexMain", ShaderContractStage.Vertex, new ShaderStageSignature(), resourceIds: vertexResources),
                new ShaderContractEntry(pixelId.ToString("D"), "PixelMain", ShaderContractStage.Pixel, new ShaderStageSignature(), resourceIds: pixelResources)
            ],
            resources: resources,
            programs:
            [
                new ShaderProgramDescriptor(programId.ToString("D"), "SurfacePass", ShaderProgramKind.Graphics,
                    [vertexId.ToString("D"), pixelId.ToString("D")])
            ],
            surfaces: surfaces,
            logicalPath: logicalPath);
        var module = new GeneratedShaderModule(
            "Typed",
            [
                new GeneratedShaderArtifact(ShaderLanguage.Hlsl, "hlsl source", "Typed.hlsl"),
                new GeneratedShaderArtifact(ShaderLanguage.Wgsl, "wgsl source", "Typed.wgsl")
            ],
            [
                new GeneratedShaderEntry("VertexMain", ShaderStageKind.Vertex),
                new GeneratedShaderEntry("PixelMain", ShaderStageKind.Pixel)
            ],
            ShaderFeature.None,
            contract);
        return (module, new ShaderProgramReference(contractId, programId));
    }

    private static WebGpuRHIDevice CreateDevice() =>
        new(new WebGpuRHIOptions
        {
            InitialWidth = 32,
            InitialHeight = 32,
            Bridge = new NullWebGpuBridge()
        });

    private sealed class RecordingCompiler : IShaderCompiler
    {
        public List<ShaderCompileRequest> Requests { get; } = [];

        public ShaderCompileResult Compile(ShaderCompileRequest request)
        {
            Requests.Add(request);
            return new ShaderCompileResult([1, 2, 3], request.Name, FromCache: false);
        }
    }

    private sealed class TestSurfaceResolver(ShaderAsset shader) : IShaderSurfaceResolver
    {
        public ShaderAsset ResolveSurface(ShaderSurfaceReference surface) => shader;
    }
}
