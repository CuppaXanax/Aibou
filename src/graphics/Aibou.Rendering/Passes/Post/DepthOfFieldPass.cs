using System.Runtime.InteropServices;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Evaluates thin-lens Circle-of-Confusion and a 16-tap golden-angle Vogel-disk bokeh gather in HDR before bloom and tone mapping.
/// </summary>
internal sealed class DepthOfFieldPass : IRenderPass, IManagedPipelinePass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private RenderGraphResourceId _source;
    private RenderGraphResourceId _normalDepth;
    private RenderGraphResourceId _target;

    private IRhiDevice? _pipelineDevice;
    private RhiPipelineHandle _dofPipeline;
    private readonly RhiTextureHandle[] _mrtScratch = new RhiTextureHandle[1];
    private readonly uint[] _rootConstScratch = new uint[8];

    /// <summary>The graph pass name.</summary>
    public string Name => "DepthOfFieldPass";

    /// <summary>The post-process stage.</summary>
    public RenderPassStage Stage => RenderPassStage.PostProcess;

    /// <summary>Runs after TAA and before motion blur and bloom.</summary>
    public int Order => -40;

    /// <summary>Declares the HDR input, normal-depth input, and DoF output target.</summary>
    public void Setup(RenderGraphBuilder builder)
    {
        _source = builder.FindTexture("TaaHistory");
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

        _normalDepth = builder.FindTexture("NormalDepth");
        _target = builder.DeclareTransientTexture("DofColor",
            new RhiTextureDesc(builder.PostWidth, builder.PostHeight, RhiFormat.R16G16B16A16_Float,
                RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource,
                DebugName: "DofColor"));

        builder.UseTexture(_source, RhiResourceState.ShaderResource);
        builder.UseTexture(_normalDepth, RhiResourceState.ShaderResource);
        builder.UseTexture(_target, RhiResourceState.RenderTarget);
    }

    /// <summary>Executes the HDR bokeh depth-of-field pass.</summary>
    public void Execute(RenderGraphContext ctx) =>
        ExecuteDepthOfField(ctx, ctx.GetTexture(_source), ctx.GetTexture(_normalDepth), ctx.GetTexture(_target));

    /// <inheritdoc />
    public void Initialize(RendererSubsystem renderer, string? customPostHlsl = null)
    {
        var device = renderer.RhiDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        _pipelineDevice = device;
        var oldPipeline = _dofPipeline;
        string source = renderer.ShaderLibrary is not null &&
            renderer.ShaderLibrary.SourceProvider.TryReadSource("Hlsl/Passes/DepthOfField.hlsl", out string resolved)
            ? resolved : DepthOfFieldShader.Hlsl;
        var vs = compiler.Compile(new ShaderCompileRequest("AibouDofVS", BuiltInShaders.SelectSource(device, source, DepthOfFieldShader.Wgsl), "DofVS", ShaderStage.Vertex));
        var ps = compiler.Compile(new ShaderCompileRequest("AibouDofPS", BuiltInShaders.SelectSource(device, source, DepthOfFieldShader.Wgsl), "DofPS", ShaderStage.Pixel));
        _dofPipeline = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = vs.Bytecode,
            PixelShaderBytecode = ps.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RhiFormat.R16G16B16A16_Float],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BindingModel = RhiBindingModel.Post,
            VertexEntryPoint = "DofVS",
            PixelEntryPoint = "DofPS",
            DebugName = "DepthOfFieldPSO"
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

        if (_dofPipeline.IsValid)
        {
            device.DestroyPipeline(_dofPipeline);
        }

        _pipelineDevice = null;
    }

    internal void ExecuteDepthOfField(RenderGraphContext ctx, RhiTextureHandle source, RhiTextureHandle normalDepth, RhiTextureHandle target)
    {
        uint w = ctx.PostWidth;
        uint h = ctx.PostHeight;
        var cmd = ctx.CommandList;
        _mrtScratch[0] = target;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RhiViewport(0, 0, w, h));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)w, (int)h));
        cmd.SetPipeline(_dofPipeline);
        cmd.SetTexture(0, source);
        cmd.SetTexture(1, normalDepth);

        var rc = new DepthOfFieldRootConstants
        {
            ColorTextureIndex = ctx.Renderer.RhiDevice.GetBindlessIndex(source).Index,
            DepthTextureIndex = ctx.Renderer.RhiDevice.GetBindlessIndex(normalDepth).Index,
            FocusDistance = MathF.Max(0.05f, ctx.Renderer.Options.DofFocusDistance),
            FocalRange = MathF.Max(0.05f, ctx.Renderer.Options.DofFocalRange),
            MaxBlurRadius = MathF.Max(0f, ctx.Renderer.Options.DofMaxBlurRadius),
            InvWidth = 1.0f / System.Math.Max(1u, w),
            InvHeight = 1.0f / System.Math.Max(1u, h)
        };
        MemoryMarshal.Cast<DepthOfFieldRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1))
            .CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 8));
        cmd.DrawInstanced(3);
        ctx.Renderer.IncrementDrawCalls();
    }
}
