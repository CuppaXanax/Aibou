using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Sprites;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Renders sprites queued in a <see cref="SpriteBatch"/> onto the swap-chain back buffer (or a custom virtual-resolution
/// <see cref="RenderGraph"/> target) at stage <c>Overlay - 50</c> by default, allowing <see cref="UiOverlayPass"/> to composite HUD elements on top.
/// </summary>
public sealed class SpriteBatchPass : IRenderPass, IDisposable
{
    private readonly IRhiDevice _device;
    private readonly QuadBatcher _batcher;
    private readonly SpriteBatch _spriteBatch;
    private readonly IShaderSourceProvider? _sources;
    private readonly string _targetTextureName;
    private readonly uint _targetWidth;
    private readonly uint _targetHeight;
    private readonly RhiFormat? _targetFormat;
    private readonly Color4? _clearColor;
    private readonly RenderPassStage _stage;
    private readonly RhiTextureHandle[] _rtScratch = new RhiTextureHandle[1];
    private RenderGraphResourceId _target;
    private bool _shaderInitialized;
    private bool _disposed;

    /// <inheritdoc />
    public string Name => "SpriteBatchPass";

    /// <inheritdoc />
    public RenderPassStage Stage => _stage;

    /// <summary>
    /// Gets the <see cref="SpriteBatch"/> instance rendered by this pass.
    /// </summary>
    public SpriteBatch Batch => _spriteBatch;

    /// <summary>
    /// Gets the logical <see cref="RenderGraph"/> texture name targeted by this pass.
    /// </summary>
    public string TargetTextureName => _targetTextureName;

    /// <summary>
    /// Initializes a new instance of the <see cref="SpriteBatchPass"/> class.
    /// </summary>
    /// <param name="device">The RHI device.</param>
    /// <param name="spriteBatch">The <see cref="SpriteBatch"/> rendered by this pass.</param>
    /// <param name="compiler">Shader compiler registered by the graphics backend.</param>
    /// <param name="sources">Optional shader source provider override.</param>
    /// <param name="targetTextureName">Logical <see cref="RenderGraph"/> texture name to render into (default <c>"BackBuffer"</c>).</param>
    /// <param name="targetWidth">Optional virtual render target width in pixels (0 uses the renderer backbuffer width).</param>
    /// <param name="targetHeight">Optional virtual render target height in pixels (0 uses the renderer backbuffer height).</param>
    /// <param name="targetFormat">Optional format for a custom virtual render target (defaults to <see cref="RhiFormat.R8G8B8A8_UNorm"/> when creating a transient target).</param>
    /// <param name="clearColor">Optional clear color applied to the target before drawing sprites.</param>
    /// <param name="stage">Optional render pass stage (defaults to <c>Overlay - 50</c>).</param>
    public SpriteBatchPass(
        IRhiDevice device,
        SpriteBatch spriteBatch,
        IShaderCompiler? compiler = null,
        IShaderSourceProvider? sources = null,
        string targetTextureName = "BackBuffer",
        uint targetWidth = 0,
        uint targetHeight = 0,
        RhiFormat? targetFormat = null,
        Color4? clearColor = null,
        RenderPassStage? stage = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(spriteBatch);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetTextureName);
        _device = device;
        _spriteBatch = spriteBatch;
        _sources = sources;
        _targetTextureName = targetTextureName;
        _targetWidth = targetWidth;
        _targetHeight = targetHeight;
        _targetFormat = targetFormat;
        _clearColor = clearColor;
        _stage = stage ?? (RenderPassStage)((int)RenderPassStage.Overlay - 50);
        IShaderCompiler resolvedCompiler = compiler
            ?? throw new ArgumentNullException(nameof(compiler), "An IShaderCompiler is required for SpriteBatchPass.");
        _batcher = new QuadBatcher(device, resolvedCompiler, spriteBatch.MaxSprites);
    }

    /// <inheritdoc />
    public void Setup(RenderGraphBuilder builder)
    {
        if (string.Equals(_targetTextureName, "BackBuffer", StringComparison.Ordinal))
        {
            _target = builder.FindTexture("BackBuffer");
        }
        else
        {
            _target = builder.FindTexture(_targetTextureName);
            if (!_target.IsValid && _targetWidth > 0 && _targetHeight > 0)
            {
                RhiFormat fmt = _targetFormat ?? RhiFormat.R8G8B8A8_UNorm;
                _target = builder.DeclareTransientTexture(
                    _targetTextureName,
                    new RhiTextureDesc(
                        _targetWidth,
                        _targetHeight,
                        fmt,
                        RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource,
                        DebugName: _targetTextureName));
            }
        }

        if (_target.IsValid)
        {
            builder.UseTexture(_target, RhiResourceState.RenderTarget);
        }
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext context)
    {
        if (_disposed)
        {
            return;
        }

        RhiTextureHandle target = context.GetTexture(_target);
        uint width = _targetWidth > 0 ? _targetWidth : (context.Renderer?.Options.Width ?? 0);
        uint height = _targetHeight > 0 ? _targetHeight : (context.Renderer?.Options.Height ?? 0);
        if (!target.IsValid || width == 0 || height == 0)
        {
            _spriteBatch.Clear();
            return;
        }

        if (_clearColor.HasValue)
        {
            _rtScratch[0] = target;
            context.CommandList.SetRenderTargets(_rtScratch.AsSpan(0, 1));
            context.CommandList.ClearRenderTarget(target, _clearColor.Value);
        }

        if (!_shaderInitialized)
        {
            string spriteHlsl = (_sources is not null && _sources.TryReadSource(BuiltInShaders.SpriteBatchHlslPath, out string overrideSrc))
                ? overrideSrc
                : (context.Renderer?.ShaderLibrary is not null && context.Renderer.ShaderLibrary.SourceProvider.TryReadSource(BuiltInShaders.SpriteBatchHlslPath, out string libSrc))
                    ? libSrc
                    : BuiltInShaders.SpriteBatchHlsl;

            _batcher.EnsureInitialized(
                "AibouSpriteVS",
                "AibouSpritePS",
                BuiltInShaders.SelectSource(_device, spriteHlsl, BuiltInShaders.SpriteBatchWgsl),
                "SpriteVS",
                "SpritePS",
                "SpriteBatch");
            _shaderInitialized = true;
        }

        RhiFormat? effectiveFormat = string.Equals(_targetTextureName, "BackBuffer", StringComparison.Ordinal)
            ? _targetFormat
            : (_targetFormat ?? RhiFormat.R8G8B8A8_UNorm);

        _spriteBatch.Execute(
            _batcher,
            context.CommandList,
            context.FrameIndex,
            target,
            width,
            height,
            effectiveFormat);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _batcher.Dispose();
    }
}
