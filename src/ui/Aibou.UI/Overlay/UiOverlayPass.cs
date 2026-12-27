using System.Numerics;
using System.Drawing;
using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Sprites;
using Aibou.Rendering.UI;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Renders an immediate-mode 2D UI overlay directly onto the swap-chain back buffer during <see cref="RenderPassStage.Overlay"/>
/// using a preallocated quad ring, an embedded 8x8 bitmap font atlas, alpha blending, DPI scaling, and zero steady-state managed allocations.
/// </summary>
public sealed class UiOverlayPass : IRenderPass, IDisposable, IOutputFormatListener
{
    private readonly IRHIDevice _device;
    /// <summary>
    /// Default maximum number of 2D quads queued in a single frame.
    /// </summary>
    public const int MaxQuads = 4096;

    private readonly QuadBatcher _batcher;
    private readonly IShaderSourceProvider? _sources;
    private readonly UiVertex[] _vertices;
    private readonly UiBatch[] _batches;

    private RenderGraphResourceId _backBuffer;
    private int _quadCount;
    private int _droppedQuads;
    private int _batchCount;
    private bool _shaderInitialized;
    private bool _disposed;
    private RectangleF? _clipRect;

    /// <inheritdoc />
    public string Name => "UiOverlayPass";

    /// <inheritdoc />
    public RenderPassStage Stage => RenderPassStage.Overlay;

    /// <inheritdoc />
    public RenderPassScope Scope => RenderPassScope.AfterViews;

    /// <summary>
    /// Gets or sets the logical-to-physical DPI scaling factor applied to all queued 2D coordinates and sizes.
    /// </summary>
    public float DpiScale { get; set; } = 1.0f;

    /// <summary>
    /// Gets the number of quads currently queued for the upcoming frame.
    /// </summary>
    public int QueuedQuadCount => _quadCount;

    /// <summary>Maximum number of quads this overlay can queue per frame.</summary>
    public int QuadCapacity => _batcher.Capacity;

    /// <summary>
    /// Gets the number of quads rendered during the most recent executed frame.
    /// </summary>
    public int QuadsDrawnLastFrame { get; private set; }

    /// <summary>
    /// Gets the number of quads rejected above <see cref="QuadCapacity"/> in the most recent executed frame.
    /// </summary>
    public int DroppedQuadsLastFrame { get; private set; }

    /// <summary>Sets the back-buffer pixel scissor applied to subsequently queued quads.</summary>
    public void SetClipRect(RectangleF? pixelRect)
    {
        if (pixelRect is { } rect &&
            (!float.IsFinite(rect.X) || !float.IsFinite(rect.Y) ||
             !float.IsFinite(rect.Width) || !float.IsFinite(rect.Height) ||
             rect.Width <= 0f || rect.Height <= 0f))
        {
            throw new ArgumentOutOfRangeException(nameof(pixelRect), pixelRect, "A UI clip rectangle must be finite and non-empty.");
        }

        _clipRect = pixelRect;
    }

    /// <summary>Clears the clip applied to subsequently queued quads.</summary>
    public void ClearClipRect() => _clipRect = null;

    /// <summary>
    /// Initializes a new instance of the <see cref="UiOverlayPass"/> class.
    /// </summary>
    public UiOverlayPass(IRHIDevice device, IShaderCompiler? compiler = null, IShaderSourceProvider? sources = null)
        : this(device, MaxQuads, compiler, sources)
    {
    }

    /// <summary>Creates an overlay with an explicit per-frame quad capacity.</summary>
    public UiOverlayPass(IRHIDevice device, int quadCapacity, IShaderCompiler? compiler, IShaderSourceProvider? sources = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ValidateCapacity(quadCapacity, nameof(quadCapacity));
        _device = device;
        _sources = sources;
        IShaderCompiler resolvedCompiler = compiler
            ?? throw new ArgumentNullException(nameof(compiler), "An IShaderCompiler is required for UiOverlayPass.");
        _vertices = new UiVertex[quadCapacity * 4];
        _batches = new UiBatch[quadCapacity];
        _batcher = new QuadBatcher(device, resolvedCompiler, quadCapacity);
    }

    void IOutputFormatListener.InvalidateOutputPipelines(RHIFormat previousFormat) =>
        _batcher.InvalidatePipelinesForFormat(previousFormat);

    internal static void ValidateCapacity(int capacity, string parameterName)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity, parameterName);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(capacity,
            int.MaxValue / (4 * System.Runtime.CompilerServices.Unsafe.SizeOf<UiVertex>()), parameterName);
    }

    /// <summary>
    /// Queues a solid colored rectangle in logical UI coordinates (origin at top-left).
    /// </summary>
    public void DrawRect(Vector2 position, Vector2 size, Color4 color)
    {
        EnqueueQuad(position, size, RHITextureHandle.Invalid, color, Vector2.Zero, Vector2.One);
    }

    /// <summary>
    /// Queues a textured rectangle in logical UI coordinates with optional UV bounds and multiplicative tint.
    /// </summary>
    public void DrawTexturedRect(
        Vector2 position,
        Vector2 size,
        RHITextureHandle texture,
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
        _droppedQuads = 0;
        _clipRect = null;
    }

    /// <inheritdoc />
    public void Setup(RenderGraphBuilder builder)
    {
        _backBuffer = builder.FindTexture("BackBuffer");
        builder.UseTexture(_backBuffer, RHIResourceState.RenderTarget);
    }

    /// <summary>Prepares the overlay pipeline before the first frame, optionally during asynchronous browser warmup.</summary>
    public void Warmup(RendererSubsystem renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        InitializeShaders(renderer);
        _batcher.GetOrCreatePipeline(RHIBlendMode.AlphaBlend);
    }

    private void InitializeShaders(RendererSubsystem renderer)
    {
        if (!_shaderInitialized)
        {
            IReadOnlyList<ShaderCompileRequest> requests = UiOverlayShaders.Requests(
                _device.ShaderTarget,
                _sources,
                renderer.ShaderLibrary?.SourceProvider);
            _batcher.EnsureInitialized(requests[0], requests[1], "UiOverlay");
            _shaderInitialized = true;
        }
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext context)
    {
        InitializeShaders(context.Renderer);
        int quadCount = _quadCount;
        int batchCount = _batchCount;
        QuadsDrawnLastFrame = 0;
        DroppedQuadsLastFrame = _droppedQuads;
        Clear();

        if (quadCount == 0)
        {
            return;
        }

        RHITextureHandle backBuffer = context.GetTexture(_backBuffer);
        uint width = context.Width;
        uint height = context.Height;
        if (!backBuffer.IsValid || width == 0 || height == 0)
        {
            return;
        }

        IRHICommandList cmd = context.CommandList;
        _batcher.UploadAndBindFrame(cmd, context.FrameIndex, System.Runtime.InteropServices.MemoryMarshal.Cast<UiVertex, QuadVertex>(_vertices.AsSpan(0, quadCount * 4)), backBuffer, width, height);
        cmd.SetPipeline(_batcher.GetOrCreatePipeline(RHIBlendMode.AlphaBlend));

        uint invWidthBits = BitConverter.SingleToUInt32Bits(1.0f / width);
        uint invHeightBits = BitConverter.SingleToUInt32Bits(1.0f / height);

        bool clipped = false;
        for (int b = 0; b < batchCount; b++)
        {
            ref readonly UiBatch batch = ref _batches[b];
            if (batch.ClipRect is { } clipRect)
            {
                RHIScissorRect scissor = ToScissor(clipRect, width, height);
                cmd.SetScissor(in scissor);
                clipped = true;
            }
            else if (clipped)
            {
                cmd.SetScissor(new RHIScissorRect(0, 0, (int)width, (int)height));
            }

            _batcher.DrawSegment(cmd, batch.Texture, invWidthBits, invHeightBits, 0u, batch.StartQuad, batch.QuadCount);
        }

        if (clipped)
        {
            cmd.SetScissor(new RHIScissorRect(0, 0, (int)width, (int)height));
        }

        QuadsDrawnLastFrame = quadCount;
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
        RHITextureHandle texture,
        Color4 color,
        Vector2 uvMin,
        Vector2 uvMax)
    {
        if (_quadCount >= QuadCapacity)
        {
            _droppedQuads++;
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

        if (_batchCount > 0 && _batches[_batchCount - 1].Texture == texture &&
            _batches[_batchCount - 1].ClipRect == _clipRect)
        {
            _batches[_batchCount - 1].QuadCount++;
        }
        else
        {
            _batches[_batchCount++] = new UiBatch
            {
                Texture = texture,
                StartQuad = _quadCount,
                QuadCount = 1,
                ClipRect = _clipRect
            };
        }

        _quadCount++;
    }

    private static RHIScissorRect ToScissor(RectangleF rect, uint width, uint height)
    {
        int left = (int)Math.Clamp(MathF.Floor(rect.Left), 0f, width);
        int top = (int)Math.Clamp(MathF.Floor(rect.Top), 0f, height);
        int right = (int)Math.Clamp(MathF.Ceiling(rect.Right), 0f, width);
        int bottom = (int)Math.Clamp(MathF.Ceiling(rect.Bottom), 0f, height);
        return new RHIScissorRect(left, top, right, bottom);
    }

    private struct UiBatch
    {
        public RHITextureHandle Texture;
        public int StartQuad;
        public int QuadCount;
        public RectangleF? ClipRect;
    }
}
