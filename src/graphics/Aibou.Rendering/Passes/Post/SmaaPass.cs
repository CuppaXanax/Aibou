using System.Runtime.InteropServices;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.BuiltIn;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

internal sealed class SmaaPass(RendererOptions options, RhiFormat outputFormat) : IRenderPass, IManagedPipelinePass
{
    private const int RootConstantCount = 4;
    private readonly RhiTextureHandle[] _targetScratch = new RhiTextureHandle[1];
    private readonly uint[] _constantScratch = new uint[RootConstantCount];
    private IRhiDevice? _pipelineDevice;
    private RhiPipelineHandle _pipeline;
    private RenderGraphResourceId _source;
    private RenderGraphResourceId _target;

    public string Name => nameof(SmaaPass);
    public RenderPassStage Stage => RenderPassStage.PostProcess;
    public RenderPassScope Scope => RenderPassScope.PerView;
    public int Order => 1;

    public void Setup(RenderGraphBuilder builder)
    {
        if (!options.UseSmaaPass)
        {
            return;
        }

        _source = builder.FindTexture("CustomPostAfterTonemapping");
        if (!_source.IsValid)
        {
            _source = builder.FindTexture("LdrTarget");
        }

        bool usePostTarget = options.UseInternalResolution && !options.UseTemporalUpscaling;
        _target = usePostTarget
            ? builder.DeclareTransientTexture("PostTarget", new RhiTextureDesc(builder.PostWidth,
                builder.PostHeight, outputFormat, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource,
                DebugName: "PostTarget"))
            : builder.FindTexture("BackBuffer");
        builder.UseTexture(_source, RhiResourceState.ShaderResource);
        builder.UseTexture(_target, RhiResourceState.RenderTarget);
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
        cmd.SetViewport(new RhiViewport(0, 0, ctx.PostWidth, ctx.PostHeight));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)ctx.PostWidth, (int)ctx.PostHeight));
        cmd.SetPipeline(_pipeline);
        cmd.SetTexture(0, source);
        var constants = new SmaaShader.SmaaConstants
        {
            LdrTextureIndex = ctx.Renderer.RhiDevice.GetBindlessIndex(source).Index,
            Enabled = ctx.Renderer.Options.DebugView == LightingDebugView.None &&
                ctx.Scene.RetroDitherLevels <= 0f && ctx.Scene.OutputEncoding == OutputEncoding.Srgb ? 1u : 0u
        };
        MemoryMarshal.Cast<SmaaShader.SmaaConstants, uint>(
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
        var (vs, ps) = RendererBuiltInShaderRequests.CompileEffect(
            RendererPassPlan.RendererPassFlags.Smaa, device.ShaderTarget, compiler,
            renderer.ShaderLibrary?.SourceProvider);
        var replacement = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = vs.Bytecode,
            PixelShaderBytecode = ps.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [device.BackBufferFormat],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BindingModel = RhiBindingModel.Post,
            VertexEntryPoint = "SmaaVS",
            PixelEntryPoint = "SmaaPS",
            DebugName = "LdrSmaaPSO"
        });
        if (_pipeline.IsValid)
        {
            device.DestroyPipeline(_pipeline);
        }
        _pipeline = replacement;
    }

    public void Dispose()
    {
        if (_pipelineDevice is not { } device)
        {
            return;
        }

        if (_pipeline.IsValid)
        {
            device.DestroyPipeline(_pipeline);
        }
        _pipelineDevice = null;
    }
}
