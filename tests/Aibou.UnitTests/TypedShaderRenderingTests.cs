using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.WebGpu;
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
            RhiShaderTarget.Hlsl6_6, BuiltInShaders.LightingPrograms.Sky);
        IReadOnlyList<ShaderCompileRequest> gtao = BuiltInShaders.Lighting.CreateGraphicsProgramRequests(
            RhiShaderTarget.Hlsl6_6, BuiltInShaders.LightingPrograms.Gtao);

        Assert.Equal(["LightingVS", "SkyPS"], sky.Select(static request => request.EntryPoint));
        Assert.Equal(["LightingVS", "GtaoPS"], gtao.Select(static request => request.EntryPoint));
        Assert.Equal(sky[0].Source, gtao[0].Source);
    }

    [Fact]
    public void CompileGraphicsProgram_UsesTypedCompositionAndCreatesPipeline()
    {
        using WebGpuRhiDevice device = CreateDevice();
        (GeneratedShaderModule module, ShaderProgramReference program) = CreateTypedModule();
        var compiler = new RecordingCompiler();

        CompiledGraphicsShaderProgram compiled = module.CompileGraphicsProgram(device, compiler, program);

        Assert.Equal("VertexMain", compiled.VertexEntryPoint);
        Assert.Equal("PixelMain", compiled.PixelEntryPoint);
        Assert.Equal(["VertexMain", "PixelMain"], compiler.Requests.Select(static request => request.EntryPoint));
        Assert.All(compiler.Requests, static request => Assert.Equal("wgsl", request.TargetProfile));

        RhiPipelineHandle pipeline = ShaderPipelineFactory.CreateGraphics(
            device,
            compiler,
            module,
            program,
            desc => desc with
            {
                ColorTargetFormats = [RhiFormat.R8G8B8A8_UNorm],
                DepthMode = RhiDepthMode.Disabled,
                CullMode = RhiCullMode.None
            });
        Assert.True(pipeline.IsValid);
        device.DestroyPipeline(pipeline);
    }

    [Fact]
    public void TypedProgramAndEntryReferences_RejectForeignContractsAndInvalidStages()
    {
        using WebGpuRhiDevice device = CreateDevice();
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

    private static (GeneratedShaderModule Module, ShaderProgramReference Program) CreateTypedModule()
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
                new ShaderContractEntry(vertexId.ToString("D"), "VertexMain", ShaderContractStage.Vertex, new ShaderStageSignature()),
                new ShaderContractEntry(pixelId.ToString("D"), "PixelMain", ShaderContractStage.Pixel, new ShaderStageSignature())
            ],
            programs:
            [
                new ShaderProgramDescriptor(programId.ToString("D"), "SurfacePass", ShaderProgramKind.Graphics,
                    [vertexId.ToString("D"), pixelId.ToString("D")])
            ],
            logicalPath: "Passes/Typed");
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

    private static WebGpuRhiDevice CreateDevice() =>
        new(new WebGpuRhiOptions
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
