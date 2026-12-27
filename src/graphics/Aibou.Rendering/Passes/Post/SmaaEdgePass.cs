using System.Runtime.InteropServices;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.BuiltIn;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

internal sealed class SmaaEdgePass(RendererOptions options) : IRenderPass, IManagedPipelinePass
{
    private const int RootConstantWordCount = 8;
    private readonly RHITextureHandle[] _targetScratch = new RHITextureHandle[1];
    private readonly uint[] _constantScratch = new uint[RootConstantWordCount];
    private IRHIDevice? _pipelineDevice;
    private RHIPipelineHandle _pipeline;
    private RenderGraphResourceId _source;
    private RenderGraphResourceId _target;

    public string Name => nameof(SmaaEdgePass);
    public RenderPassStage Stage => RenderPassStage.PostProcess;
    public RenderPassScope Scope => RenderPassScope.PerView;
    public int Order => 1;

    public void Setup(RenderGraphBuilder builder)
    {
        if (!options.UseSmaaPass)
        {
            return;
        }
        _source = SmaaRenderPassUtilities.FindLdrSource(builder);
        _target = builder.DeclareTransientTexture("SmaaEdges", new RHITextureDesc(
            builder.PostWidth, builder.PostHeight, RHIFormat.R8G8B8A8_UNorm,
            RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource, DebugName: "SmaaEdges"));
        builder.UseTexture(_source, RHIResourceState.ShaderResource);
        builder.UseTexture(_target, RHIResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext ctx)
    {
        if (!options.UseSmaaPass)
        {
            return;
        }
        var source = ctx.GetTexture(_source);
        _targetScratch[0] = ctx.GetTexture(_target);
        var cmd = ctx.CommandList;
        cmd.SetRenderTargets(_targetScratch);
        SmaaRenderPassUtilities.SetViewport(ctx);
        cmd.SetPipeline(_pipeline);
        cmd.SetTexture(0, source);
        var constants = new SmaaEdgeShader.EdgeConstants
        {
            ColorTextureIndex = ctx.Renderer.RHIDevice.GetBindlessIndex(source).Index,
            Enabled = SmaaRenderPassUtilities.IsEnabled(ctx) ? 1u : 0u,
            AbsoluteThreshold = 0.035f,
            RelativeThreshold = 0.08f,
            LocalContrastFactor = 0.5f
        };
        MemoryMarshal.Cast<SmaaEdgeShader.EdgeConstants, uint>(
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
        var (vs, ps) = RendererBuiltInShaderRequests.CompileSmaaEdges(
            device.ShaderTarget, compiler, renderer.ShaderLibrary?.SourceProvider);
        _pipeline = SmaaRenderPassUtilities.CreatePipeline(device, vs, ps, RHIFormat.R8G8B8A8_UNorm,
            "SmaaEdgePSO", "EdgeVS", "EdgePS");
    }

    public void Dispose() => SmaaRenderPassUtilities.DestroyPipeline(ref _pipeline, ref _pipelineDevice);
}
