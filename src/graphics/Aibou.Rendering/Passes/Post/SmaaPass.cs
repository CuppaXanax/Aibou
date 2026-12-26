using System.Runtime.InteropServices;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.BuiltIn;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

internal sealed class SmaaPass(RendererOptions options, RhiFormat outputFormat) : IRenderPass, IManagedPipelinePass
{
    private const int RootConstantWordCount = 4;
    private readonly RhiTextureHandle[] _targetScratch = new RhiTextureHandle[1];
    private readonly uint[] _constantScratch = new uint[RootConstantWordCount];
    private IRhiDevice? _pipelineDevice;
    private RhiPipelineHandle _pipeline;
    private RenderGraphResourceId _source;
    private RenderGraphResourceId _weights;
    private RenderGraphResourceId _target;

    public string Name => nameof(SmaaPass);
    public RenderPassStage Stage => RenderPassStage.PostProcess;
    public RenderPassScope Scope => RenderPassScope.PerView;
    public int Order => 3;

    public void Setup(RenderGraphBuilder builder)
    {
        if (!options.UseSmaaPass)
        {
            return;
        }
        _source = SmaaRenderPassUtilities.FindLdrSource(builder);
        _weights = builder.FindTexture("SmaaBlendWeights");
        bool usePostTarget = options.UseInternalResolution && !options.UseTemporalUpscaling;
        _target = usePostTarget
            ? builder.DeclareTransientTexture("PostTarget", new RhiTextureDesc(builder.PostWidth,
                builder.PostHeight, outputFormat, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource,
                DebugName: "PostTarget"))
            : builder.FindTexture("BackBuffer");
        builder.UseTexture(_source, RhiResourceState.ShaderResource);
        builder.UseTexture(_weights, RhiResourceState.ShaderResource);
        builder.UseTexture(_target, RhiResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext ctx)
    {
        if (!options.UseSmaaPass)
        {
            return;
        }
        var source = ctx.GetTexture(_source);
        var weights = ctx.GetTexture(_weights);
        _targetScratch[0] = ctx.GetTexture(_target);
        var cmd = ctx.CommandList;
        cmd.SetRenderTargets(_targetScratch);
        SmaaRenderPassUtilities.SetViewport(ctx);
        cmd.SetPipeline(_pipeline);
        cmd.SetTexture(0, source);
        cmd.SetTexture(1, weights);
        var constants = new SmaaNeighborhoodShader.NeighborhoodConstants
        {
            ColorTextureIndex = ctx.Renderer.RhiDevice.GetBindlessIndex(source).Index,
            BlendTextureIndex = ctx.Renderer.RhiDevice.GetBindlessIndex(weights).Index,
            Enabled = SmaaRenderPassUtilities.IsEnabled(ctx) ? 1u : 0u
        };
        MemoryMarshal.Cast<SmaaNeighborhoodShader.NeighborhoodConstants, uint>(
            MemoryMarshal.CreateReadOnlySpan(ref constants, 1)).CopyTo(_constantScratch);
        cmd.SetRootConstants(0, _constantScratch);
        cmd.DrawInstanced(3);
        ctx.Renderer.IncrementDrawCalls();
    }

    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RhiDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        _pipelineDevice = device;
        var (vs, ps) = RendererBuiltInShaderRequests.CompileSmaaNeighborhood(
            device.ShaderTarget, compiler, renderer.ShaderLibrary?.SourceProvider);
        _pipeline = SmaaRenderPassUtilities.CreatePipeline(device, vs, ps, device.BackBufferFormat,
            "SmaaNeighborhoodPSO", "NeighborhoodVS", "NeighborhoodPS");
    }

    public void Dispose() => SmaaRenderPassUtilities.DestroyPipeline(ref _pipeline, ref _pipelineDevice);
}
