using System.Runtime.InteropServices;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Applies per-object directional velocity-gather motion blur in HDR using motion vectors and linear scene depth.
/// </summary>
internal sealed class MotionBlurPass : IRenderPass, IManagedPipelinePass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private RenderGraphResourceId _source;
    private RenderGraphResourceId _motionVectors;
    private RenderGraphResourceId _normalDepth;
    private RenderGraphResourceId _target;

    private IRHIDevice? _pipelineDevice;
    private RHIPipelineHandle _motionBlurPipeline;
    private readonly RHITextureHandle[] _mrtScratch = new RHITextureHandle[1];
    private readonly uint[] _rootConstScratch = new uint[12];

    /// <summary>The graph pass name.</summary>
    public string Name => "MotionBlurPass";

    /// <summary>The post-process stage.</summary>
    public RenderPassStage Stage => RenderPassStage.PostProcess;

    /// <summary>Runs after depth of field and before bloom and tone mapping.</summary>
    public int Order => -30;

    /// <summary>Declares the HDR input, motion/depth inputs, and motion-blur output target.</summary>
    public void Setup(RenderGraphBuilder builder)
    {
        _source = builder.FindTexture("DofColor");
        if (!_source.IsValid)
        {
            _source = builder.FindTexture("TaaHistory");
        }

        if (!_source.IsValid)
        {
            _source = builder.FindTexture("CustomPostBeforeTemporal");
        }

        if (!_source.IsValid)
        {
            _source = builder.FindTexture("SsrColor");
        }

        if (!_source.IsValid)
        {
            _source = builder.FindTexture("HdrColor");
        }

        _motionVectors = builder.FindTexture("MotionVectors");
        _normalDepth = builder.FindTexture("NormalDepth");
        _target = builder.DeclareTransientTexture("MotionBlurColor",
            new RHITextureDesc(builder.PostWidth, builder.PostHeight, RHIFormat.R16G16B16A16_Float,
                RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource,
                DebugName: "MotionBlurColor"));

        builder.UseTexture(_source, RHIResourceState.ShaderResource);
        builder.UseTexture(_motionVectors, RHIResourceState.ShaderResource);
        builder.UseTexture(_normalDepth, RHIResourceState.ShaderResource);
        builder.UseTexture(_target, RHIResourceState.RenderTarget);
    }

    /// <summary>Executes the per-object motion blur pass.</summary>
    public void Execute(RenderGraphContext ctx) =>
        ExecuteMotionBlur(ctx,
            ctx.GetTexture(_source),
            ctx.GetTexture(_motionVectors),
            ctx.GetTexture(_normalDepth),
            ctx.GetTexture(_target));

    /// <inheritdoc />
    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RHIDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        _pipelineDevice = device;
        var oldPipeline = _motionBlurPipeline;
        var (vs, ps) = RendererBuiltInShaderRequests.CompileEffect(
            RendererPassPlan.RendererPassFlags.MotionBlur, device.ShaderTarget, compiler, renderer.ShaderLibrary?.SourceProvider);
        _motionBlurPipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = vs.Bytecode,
            PixelShaderBytecode = ps.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RHIFormat.R16G16B16A16_Float],
            DepthMode = RHIDepthMode.Disabled,
            CullMode = RHICullMode.None,
            BindingModel = RHIBindingModel.Post,
            VertexEntryPoint = "MotionBlurVS",
            PixelEntryPoint = "MotionBlurPS",
            DebugName = "MotionBlurPSO"
        });
        if (oldPipeline.IsValid)
        {
            device.DestroyPipeline(oldPipeline);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_pipelineDevice is not { } device)
        {
            return;
        }

        if (_motionBlurPipeline.IsValid)
        {
            device.DestroyPipeline(_motionBlurPipeline);
        }

        _pipelineDevice = null;
    }

    internal void ExecuteMotionBlur(
        RenderGraphContext ctx,
        RHITextureHandle source,
        RHITextureHandle motionVectors,
        RHITextureHandle normalDepth,
        RHITextureHandle target)
    {
        uint w = ctx.PostWidth;
        uint h = ctx.PostHeight;
        var cmd = ctx.CommandList;
        _mrtScratch[0] = target;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RHIViewport(0, 0, w, h));
        cmd.SetScissor(new RHIScissorRect(0, 0, (int)w, (int)h));
        cmd.SetPipeline(_motionBlurPipeline);
        cmd.SetTexture(0, source);
        cmd.SetTexture(1, motionVectors);
        cmd.SetTexture(2, normalDepth);

        var jitterDelta = ctx.Scene.Camera.JitterOffset - ctx.Scene.Camera.PreviousJitterOffset;
        var rc = new MotionBlurRootConstants
        {
            ColorTextureIndex = ctx.Renderer.RHIDevice.GetBindlessIndex(source).Index,
            MotionTextureIndex = ctx.Renderer.RHIDevice.GetBindlessIndex(motionVectors).Index,
            DepthTextureIndex = ctx.Renderer.RHIDevice.GetBindlessIndex(normalDepth).Index,
            Intensity = MathF.Max(0f, ctx.Renderer.Options.MotionBlurIntensity),
            MaxVelocity = Math.Clamp(ctx.Renderer.Options.MotionBlurMaxVelocity, 0f, 0.5f),
            JitterDeltaX = jitterDelta.X,
            JitterDeltaY = jitterDelta.Y,
            InvWidth = 1.0f / System.Math.Max(1u, w),
            InvHeight = 1.0f / System.Math.Max(1u, h)
        };
        MemoryMarshal.Cast<MotionBlurRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1))
            .CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 12));
        cmd.DrawInstanced(3);
        ctx.Renderer.IncrementDrawCalls();
    }
}
