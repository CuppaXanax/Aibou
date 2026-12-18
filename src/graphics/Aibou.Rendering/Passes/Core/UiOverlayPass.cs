using System.Numerics;
using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Sprites;
using Aibou.Rendering.UI;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Renders an immediate-mode 2D UI overlay directly onto the swap-chain back buffer during <see cref="RenderPassStage.Overlay"/>
/// using a fixed 4,096-quad ring, an embedded 8x8 bitmap font atlas, alpha blending, DPI scaling, and zero steady-state managed allocations.
/// </summary>
public sealed class UiOverlayPass : IRenderPass, IDisposable
{
    private readonly IRhiDevice _device;
    /// <summary>
    /// Gets the maximum number of 2D quads that can be queued in a single frame.
    /// </summary>
    public const int MaxQuads = 4096;

    private readonly QuadBatcher _batcher;
    private readonly IShaderSourceProvider? _sources;
    private readonly UiVertex[] _vertices = new UiVertex[MaxQuads * 4];
    private readonly SpriteBatchSegment[] _batches = new SpriteBatchSegment[MaxQuads];

    private RenderGraphResourceId _backBuffer;
    private int _quadCount;
    private int _batchCount;
    private bool _shaderInitialized;
    private bool _disposed;

    /// <inheritdoc />
    public string Name => "UiOverlayPass";

    /// <inheritdoc />
    public RenderPassStage Stage => RenderPassStage.Overlay;

    /// <summary>
    /// Gets or sets the logical-to-physical DPI scaling factor applied to all queued 2D coordinates and sizes.
    /// </summary>
    public float DpiScale { get; set; } = 1.0f;

    /// <summary>
    /// Gets the number of quads currently queued for the upcoming frame.
    /// </summary>
    public int QueuedQuadCount => _quadCount;

    /// <summary>
    /// Gets the number of quads rendered during the most recent executed frame.
    /// </summary>
    public int QuadsDrawnLastFrame { get; private set; }

    /// <summary>
    /// Gets the number of quads dropped due to exceeding <see cref="MaxQuads"/> during the current frame.
    /// </summary>
    public int DroppedQuadsLastFrame { get; private set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="UiOverlayPass"/> class.
    /// </summary>
    public UiOverlayPass(IRhiDevice device, IShaderCompiler? compiler = null, IShaderSourceProvider? sources = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        _device = device;
        _sources = sources;
        IShaderCompiler resolvedCompiler = compiler
            ?? throw new ArgumentNullException(nameof(compiler), "An IShaderCompiler is required for UiOverlayPass.");
        _batcher = new QuadBatcher(device, resolvedCompiler, MaxQuads);
    }

    /// <summary>
    /// Queues a solid colored rectangle in logical UI coordinates (origin at top-left).
    /// </summary>
    public void DrawRect(Vector2 position, Vector2 size, Color4 color)
    {
        EnqueueQuad(position, size, RhiTextureHandle.Invalid, color, Vector2.Zero, Vector2.One);
    }

    /// <summary>
    /// Queues a textured rectangle in logical UI coordinates with optional UV bounds and multiplicative tint.
    /// </summary>
    public void DrawTexturedRect(
        Vector2 position,
        Vector2 size,
        RhiTextureHandle texture,
        Color4 tint,
        Vector2 uvMin = default,
        Vector2 uvMax = default)
    {
        if (uvMin == Vector2.Zero && uvMax == Vector2.Zero)
        {
            uvMax = Vector2.One;
        }
        EnqueueQuad(position, size, texture, tint, uvMin, uvMax);
    }

    /// <summary>
    /// Queues bitmap-font text rendered from a character span without heap allocation.
    /// Supports <c>'\n'</c> line breaks and scales glyph size by <paramref name="scale"/>.
    /// </summary>
    public void DrawText(Vector2 position, ReadOnlySpan<char> text, Color4 color, float scale = 1.0f)
    {
        if (text.IsEmpty || scale <= 0f)
        {
            return;
        }

        float advance = BitmapFont8x8.GlyphSize * scale;
        float lineHeight = (BitmapFont8x8.GlyphSize + 2) * scale;
        float cursorX = position.X;
        float cursorY = position.Y;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r')
            {
                continue;
            }

            if (c == '\n')
            {
                cursorX = position.X;
                cursorY += lineHeight;
                continue;
            }

            if (c != ' ')
            {
                BitmapFont8x8.GetGlyphUv(c, out Vector2 uvMin, out Vector2 uvMax);
                EnqueueQuad(
                    new Vector2(cursorX, cursorY),
                    new Vector2(advance, advance),
                    QuadBatcher.FontTextureSentinel,
                    color,
                    uvMin,
                    uvMax);
            }

            cursorX += advance;
        }
    }

    /// <summary>
    /// Clears all queued quads without rendering them.
    /// </summary>
    public void Clear()
    {
        _quadCount = 0;
        _batchCount = 0;
        DroppedQuadsLastFrame = 0;
    }

    /// <inheritdoc />
    public void Setup(RenderGraphBuilder builder)
    {
        _backBuffer = builder.FindTexture("BackBuffer");
        builder.UseTexture(_backBuffer, RhiResourceState.RenderTarget);
    }

    /// <summary>Prepares the overlay pipeline before the first frame, optionally during asynchronous browser warmup.</summary>
    public void Warmup(RendererSubsystem renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        InitializeShaders(renderer);
        _batcher.GetOrCreatePipeline(RhiBlendMode.AlphaBlend);
    }

    private void InitializeShaders(RendererSubsystem renderer)
    {
        if (!_shaderInitialized)
        {
            string uiHlsl = (_sources is not null && _sources.TryReadSource(BuiltInShaders.UiOverlayHlslPath, out string overrideSrc))
                ? overrideSrc
                : (renderer.ShaderLibrary is not null && renderer.ShaderLibrary.SourceProvider.TryReadSource(BuiltInShaders.UiOverlayHlslPath, out string libSrc))
                    ? libSrc
                    : BuiltInShaders.UiOverlayHlsl;

            _batcher.EnsureInitialized(
                "AibouUiVS",
                "AibouUiPS",
                BuiltInShaders.SelectSource(_device, uiHlsl, BuiltInShaders.UiOverlayWgsl),
                "UiVS",
                "UiPS",
                "UiOverlay");
            _shaderInitialized = true;
        }
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext context)
    {
        InitializeShaders(context.Renderer);
        int quadCount = _quadCount;
        int batchCount = _batchCount;
        QuadsDrawnLastFrame = quadCount;

        if (quadCount == 0)
        {
            return;
        }

        RhiTextureHandle backBuffer = context.GetTexture(_backBuffer);
        uint width = context.Renderer.Options.Width;
        uint height = context.Renderer.Options.Height;
        if (!backBuffer.IsValid || width == 0 || height == 0)
        {
            _quadCount = 0;
            _batchCount = 0;
            return;
        }

        IRhiCommandList cmd = context.CommandList;
        _batcher.UploadAndBindFrame(cmd, context.FrameIndex, _vertices.AsSpan(0, quadCount * 4), backBuffer, width, height);
        RhiPipelineHandle pipeline = _batcher.GetOrCreatePipeline(RhiBlendMode.AlphaBlend);
        if (!pipeline.IsValid && context.Renderer.Compiler is ShaderVariantArchive { IsVerificationMode: true })
        {
            _quadCount = 0;
            _batchCount = 0;
            return;
        }
        cmd.SetPipeline(pipeline);

        uint invWidthBits = BitConverter.SingleToUInt32Bits(1.0f / width);
        uint invHeightBits = BitConverter.SingleToUInt32Bits(1.0f / height);

        for (int b = 0; b < batchCount; b++)
        {
            ref readonly SpriteBatchSegment batch = ref _batches[b];
            _batcher.DrawSegment(cmd, batch.Texture, invWidthBits, invHeightBits, 0u, batch.StartQuad, batch.QuadCount);
        }

        _quadCount = 0;
        _batchCount = 0;
        DroppedQuadsLastFrame = 0;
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

    private void EnqueueQuad(
        Vector2 position,
        Vector2 size,
        RhiTextureHandle texture,
        Color4 color,
        Vector2 uvMin,
        Vector2 uvMax)
    {
        if (_quadCount >= MaxQuads)
        {
            DroppedQuadsLastFrame++;
            return;
        }

        float dpi = DpiScale > 0f ? DpiScale : 1.0f;
        float x0 = position.X * dpi;
        float y0 = position.Y * dpi;
        float x1 = (position.X + size.X) * dpi;
        float y1 = (position.Y + size.Y) * dpi;

        int vBase = _quadCount * 4;
        _vertices[vBase + 0] = new UiVertex(new Vector2(x0, y0), new Vector2(uvMin.X, uvMin.Y), color);
        _vertices[vBase + 1] = new UiVertex(new Vector2(x1, y0), new Vector2(uvMax.X, uvMin.Y), color);
        _vertices[vBase + 2] = new UiVertex(new Vector2(x1, y1), new Vector2(uvMax.X, uvMax.Y), color);
        _vertices[vBase + 3] = new UiVertex(new Vector2(x0, y1), new Vector2(uvMin.X, uvMax.Y), color);

        if (_batchCount > 0 && _batches[_batchCount - 1].Texture == texture)
        {
            _batches[_batchCount - 1].QuadCount++;
        }
        else
        {
            _batches[_batchCount++] = new SpriteBatchSegment
            {
                Texture = texture,
                StartQuad = _quadCount,
                QuadCount = 1
            };
        }

        _quadCount++;
    }
}
