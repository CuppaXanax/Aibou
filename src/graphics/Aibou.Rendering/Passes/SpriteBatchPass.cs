using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Sprites;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Renders sprites queued in a <see cref="SpriteBatch"/> onto the swap-chain back buffer at stage <c>Overlay - 50</c>,
/// allowing <see cref="UiOverlayPass"/> to composite HUD elements on top.
/// </summary>
public sealed class SpriteBatchPass : IRenderPass, IDisposable
{
    private readonly QuadBatcher _batcher;
    private readonly SpriteBatch _spriteBatch;
    private RenderGraphResourceId _backBuffer;
    private bool _disposed;

    /// <inheritdoc />
    public string Name => "SpriteBatchPass";

    /// <inheritdoc />
    public RenderPassStage Stage => (RenderPassStage)((int)RenderPassStage.Overlay - 50);

    /// <summary>
    /// Gets the <see cref="SpriteBatch"/> instance rendered by this pass.
    /// </summary>
    public SpriteBatch Batch => _spriteBatch;

    /// <summary>
    /// Initializes a new instance of the <see cref="SpriteBatchPass"/> class.
    /// </summary>
    public SpriteBatchPass(IRhiDevice device, SpriteBatch spriteBatch, IShaderCompiler? compiler = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(spriteBatch);
        _spriteBatch = spriteBatch;
        IShaderCompiler resolvedCompiler = compiler
            ?? (device.BackendName == "WebGPU"
                ? new PrecompiledWgslShaderCompiler()
                : throw new ArgumentNullException(nameof(compiler), "An IShaderCompiler is required for SpriteBatchPass."));
        _batcher = new QuadBatcher(device, resolvedCompiler, spriteBatch.MaxSprites);
    }

    /// <inheritdoc />
    public void Setup(RenderGraphBuilder builder)
    {
        _backBuffer = builder.FindTexture("BackBuffer");
        builder.UseTexture(_backBuffer, RhiResourceState.RenderTarget);
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext context)
    {
        if (_disposed) return;

        RhiTextureHandle backBuffer = context.GetTexture(_backBuffer);
        uint width = context.Renderer.Options.Width;
        uint height = context.Renderer.Options.Height;
        if (!backBuffer.IsValid || width == 0 || height == 0)
        {
            _spriteBatch.Clear();
            return;
        }

        _batcher.EnsureInitialized(
            "AibouSpriteVS",
            "AibouSpritePS",
            BuiltInShaders.SpriteBatchHlsl,
            "SpriteVS",
            "SpritePS",
            "SpriteBatch");

        _spriteBatch.Execute(
            _batcher,
            context.CommandList,
            context.FrameIndex,
            backBuffer,
            width,
            height);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _batcher.Dispose();
    }
}
