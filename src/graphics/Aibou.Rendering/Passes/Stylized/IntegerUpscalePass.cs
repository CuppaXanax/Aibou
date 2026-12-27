using System.Runtime.InteropServices;
using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Nearest-neighbor upscales a low-resolution virtual render target to the destination target (default <c>"BackBuffer"</c>)
/// using the largest integer scale factor centered in the viewport with letterbox bars.
/// </summary>
public sealed class IntegerUpscalePass : IRenderPass, IDisposable
{
    RenderPassScope IRenderPass.Scope => RenderPassScope.PerView;

    private readonly IRHIDevice _device;
    private readonly IShaderCompiler _compiler;
    private readonly string _sourceTextureName;
    private readonly string _targetTextureName;
    private readonly uint _sourceWidth;
    private readonly uint _sourceHeight;
    private readonly uint _targetWidth;
    private readonly uint _targetHeight;
    private readonly Color4 _letterboxColor;
    private readonly RenderPassStage _stage;
    private readonly int _order;
    private readonly RHITextureHandle[] _rtScratch = new RHITextureHandle[1];
    private readonly uint[] _rootConstScratch = new uint[12];

    private RenderGraphResourceId _source;
    private RenderGraphResourceId _target;
    private RHIPipelineHandle _pipeline;
    private bool _disposed;

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public RenderPassStage Stage => _stage;

    /// <inheritdoc />
    public int Order => _order;

    /// <summary>
    /// Initializes a new instance of the <see cref="IntegerUpscalePass"/> class.
    /// </summary>
    /// <param name="device">The RHI device used to create the upscale pipeline.</param>
    /// <param name="sourceTextureName">The <see cref="RenderGraph"/> logical name of the low-resolution virtual render target.</param>
    /// <param name="sourceWidth">Width of the virtual render target in pixels.</param>
    /// <param name="sourceHeight">Height of the virtual render target in pixels.</param>
    /// <param name="compiler">Shader compiler registered by the graphics backend.</param>
    /// <param name="targetTextureName">Destination <see cref="RenderGraph"/> texture name (default <c>"BackBuffer"</c>).</param>
    /// <param name="letterboxColor">Color used for letterbox/pillarbox bars outside the centered integer-scaled viewport (default opaque black).</param>
    /// <param name="stage">Optional render pass stage (default <c>Overlay - 25</c>).</param>
    /// <param name="order">Optional ordering tie-breaker within <paramref name="stage"/>.</param>
    /// <param name="targetWidth">Optional explicit destination width in pixels; <c>0</c> uses the renderer back-buffer width.</param>
    /// <param name="targetHeight">Optional explicit destination height in pixels; <c>0</c> uses the renderer back-buffer height.</param>
    public IntegerUpscalePass(
        IRHIDevice device,
        string sourceTextureName,
        uint sourceWidth,
        uint sourceHeight,
        IShaderCompiler? compiler = null,
        string targetTextureName = "BackBuffer",
        Color4? letterboxColor = null,
        RenderPassStage? stage = null,
        int order = 0,
        uint targetWidth = 0,
        uint targetHeight = 0)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceTextureName);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetTextureName);
        ArgumentOutOfRangeException.ThrowIfZero(sourceWidth);
        ArgumentOutOfRangeException.ThrowIfZero(sourceHeight);

        _device = device;
        _sourceTextureName = sourceTextureName;
        _targetTextureName = targetTextureName;
        _sourceWidth = sourceWidth;
        _sourceHeight = sourceHeight;
        _targetWidth = targetWidth;
        _targetHeight = targetHeight;
        _letterboxColor = letterboxColor ?? new Color4(0f, 0f, 0f, 1f);
        _stage = stage ?? (RenderPassStage)((int)RenderPassStage.Overlay - 25);
        _order = order;
        Name = $"IntegerUpscalePass({sourceTextureName}->{targetTextureName})";
        _compiler = compiler
            ?? throw new ArgumentNullException(nameof(compiler), "An IShaderCompiler is required for IntegerUpscalePass.");
    }

    /// <inheritdoc />
    public void Setup(RenderGraphBuilder builder)
    {
        _source = builder.FindTexture(_sourceTextureName);
        if (!_source.IsValid && _sourceTextureName == "PostTarget")
        {
            _source = builder.FindTexture("CustomPostAfterTonemapping");
        }

        _target = builder.FindTexture(_targetTextureName);
        if (_source.IsValid)
        {
            builder.UseTexture(_source, RHIResourceState.ShaderResource);
        }
        if (_target.IsValid)
        {
            builder.UseTexture(_target, RHIResourceState.RenderTarget);
        }
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext context)
    {
        if (_disposed)
        {
            return;
        }

        RHITextureHandle srcHandle = context.GetTexture(_source);
        RHITextureHandle dstHandle = context.GetTexture(_target);
        uint targetW = context.ViewIndex >= 0 || _targetWidth == 0 ? context.Width : _targetWidth;
        uint targetH = context.ViewIndex >= 0 || _targetHeight == 0 ? context.Height : _targetHeight;
        if (!srcHandle.IsValid || !dstHandle.IsValid || targetW == 0 || targetH == 0)
        {
            return;
        }

        EnsurePipeline(context.Renderer);

        uint sourceW = context.ViewIndex >= 0 ? context.RenderWidth : _sourceWidth;
        uint sourceH = context.ViewIndex >= 0 ? context.RenderHeight : _sourceHeight;
        uint scaleX = targetW / sourceW;
        uint scaleY = targetH / sourceH;
        uint scale = System.Math.Max(1u, System.Math.Min(scaleX, scaleY));
        uint scaledW = sourceW * scale;
        uint scaledH = sourceH * scale;
        uint offsetX = targetW > scaledW ? (targetW - scaledW) / 2u : 0u;
        uint offsetY = targetH > scaledH ? (targetH - scaledH) / 2u : 0u;

        var cmd = context.CommandList;
        _rtScratch[0] = dstHandle;
        cmd.SetRenderTargets(_rtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RHIViewport(0, 0, targetW, targetH));
        cmd.SetScissor(new RHIScissorRect(0, 0, (int)targetW, (int)targetH));
        cmd.SetPipeline(_pipeline);
        cmd.SetTexture(0, srcHandle);

        var rc = new IntegerUpscaleRootConstants
        {
            SourceTextureIndex = _device.GetBindlessIndex(srcHandle).Index,
            SourceWidth = sourceW,
            SourceHeight = sourceH,
            Scale = scale,
            OffsetX = offsetX,
            OffsetY = offsetY,
            LetterboxR = _letterboxColor.R,
            LetterboxG = _letterboxColor.G,
            LetterboxB = _letterboxColor.B,
            LetterboxA = _letterboxColor.A
        };
        MemoryMarshal.Cast<IntegerUpscaleRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 12));
        cmd.DrawInstanced(3);
    }

    private void EnsurePipeline(RendererSubsystem? renderer)
    {
        if (_pipeline.IsValid)
        {
            return;
        }

        var (vs, ps) = RendererBuiltInShaderRequests.CompileEffect(
            RendererPassPlan.RendererPassFlags.IntegerUpscale,
            _device.ShaderTarget,
            _compiler,
            renderer?.ShaderLibrary?.SourceProvider);

        _pipeline = _device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = vs.Bytecode,
            PixelShaderBytecode = ps.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [_device.BackBufferFormat],
            DepthMode = RHIDepthMode.Disabled,
            CullMode = RHICullMode.None,
            BindingModel = RHIBindingModel.Post,
            VertexEntryPoint = "UpscaleVS",
            PixelEntryPoint = "UpscalePS",
            DebugName = "IntegerUpscalePSO"
        });
    }

    internal void InvalidateOutputPipeline()
    {
        if (_pipeline.IsValid)
        {
            _device.DestroyPipeline(_pipeline);
            _pipeline = RHIPipelineHandle.Invalid;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_pipeline.IsValid)
        {
            _device.DestroyPipeline(_pipeline);
            _pipeline = RHIPipelineHandle.Invalid;
        }
    }
}
