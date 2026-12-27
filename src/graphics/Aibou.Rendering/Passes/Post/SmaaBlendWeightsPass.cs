using System.Runtime.InteropServices;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.BuiltIn;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

internal sealed class SmaaBlendWeightsPass(RendererOptions options) : IRenderPass, IManagedPipelinePass
{
    private const int RootConstantWordCount = 4;
    private readonly RHITextureHandle[] _targetScratch = new RHITextureHandle[1];
    private readonly uint[] _constantScratch = new uint[RootConstantWordCount];
    private IRHIDevice? _pipelineDevice;
    private RHIPipelineHandle _pipeline;
    private RenderGraphResourceId _edges;
    private RenderGraphResourceId _target;

    public string Name => nameof(SmaaBlendWeightsPass);
    public RenderPassStage Stage => RenderPassStage.PostProcess;
    public RenderPassScope Scope => RenderPassScope.PerView;
    public int Order => 2;

    public void Setup(RenderGraphBuilder builder)
    {
        if (!options.UseSmaaPass)
        {
            return;
        }
        _edges = builder.FindTexture("SmaaEdges");
        _target = builder.DeclareTransientTexture("SmaaBlendWeights", new RHITextureDesc(
            builder.PostWidth, builder.PostHeight, RHIFormat.R8G8B8A8_UNorm,
            RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource, DebugName: "SmaaBlendWeights"));
        builder.UseTexture(_edges, RHIResourceState.ShaderResource);
        builder.UseTexture(_target, RHIResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext ctx)
    {
        if (!options.UseSmaaPass)
        {
            return;
        }
        var edges = ctx.GetTexture(_edges);
        _targetScratch[0] = ctx.GetTexture(_target);
        var cmd = ctx.CommandList;
        cmd.SetRenderTargets(_targetScratch);
        SmaaRenderPassUtilities.SetViewport(ctx);
        cmd.SetPipeline(_pipeline);
        cmd.SetTexture(0, edges);
        var constants = new SmaaBlendWeightShader.BlendConstants
        {
            EdgeTextureIndex = ctx.Renderer.RHIDevice.GetBindlessIndex(edges).Index,
            Enabled = SmaaRenderPassUtilities.IsEnabled(ctx) ? 1u : 0u
        };
        MemoryMarshal.Cast<SmaaBlendWeightShader.BlendConstants, uint>(
            MemoryMarshal.CreateReadOnlySpan(ref constants, 1)).CopyTo(_constantScratch);
        cmd.SetRootConstants(0, _constantScratch);
        cmd.DrawInstanced(3);
        ctx.Renderer.IncrementDrawCalls();
    }

    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RHIDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        _pipelineDevice = device;
        var (vs, ps) = RendererBuiltInShaderRequests.CompileSmaaBlendWeights(
            device.ShaderTarget, compiler, renderer.ShaderLibrary?.SourceProvider);
        _pipeline = SmaaRenderPassUtilities.CreatePipeline(device, vs, ps, RHIFormat.R8G8B8A8_UNorm,
            "SmaaBlendWeightsPSO", "BlendVS", "BlendPS");
    }

    public void Dispose() => SmaaRenderPassUtilities.DestroyPipeline(ref _pipeline, ref _pipelineDevice);
}
