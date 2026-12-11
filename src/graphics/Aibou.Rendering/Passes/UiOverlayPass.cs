using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Ui;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Renders an immediate-mode 2D UI overlay directly onto the swap-chain back buffer during <see cref="RenderPassStage.Overlay"/>
/// using a fixed 4,096-quad ring, an embedded 8x8 bitmap font atlas, alpha blending, DPI scaling, and zero steady-state managed allocations.
/// </summary>
public sealed class UiOverlayPass : IRenderPass, IDisposable
{
    /// <summary>
    /// Gets the maximum number of 2D quads that can be queued in a single frame.
    /// </summary>
    public const int MaxQuads = 4096;

    private readonly IRhiDevice _device;
    private readonly IShaderCompiler _compiler;

    private readonly UiVertex[] _vertices = new UiVertex[MaxQuads * 4];
    private readonly DrawBatch[] _batches = new DrawBatch[MaxQuads];
    private readonly RhiBufferHandle[] _vertexBuffers = new RhiBufferHandle[3];
    private readonly RhiTextureHandle[] _rtScratch = new RhiTextureHandle[1];
    private readonly uint[] _rootConstScratch = new uint[4];

    private RhiBufferHandle _indexBuffer;
    private RhiTextureHandle _whiteTexture;
    private RhiTextureHandle _fontTexture;
    private RhiPipelineHandle _pipeline;
    private RenderGraphResourceId _backBuffer;

    private int _quadCount;
    private int _batchCount;
    private bool _gpuInitialized;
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
    public UiOverlayPass(IRhiDevice device, IShaderCompiler? compiler = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        _device = device;
        _compiler = compiler
            ?? (device.BackendName == "WebGPU"
                ? new PrecompiledWgslShaderCompiler()
                : throw new ArgumentNullException(nameof(compiler), "An IShaderCompiler is required for UiOverlayPass."));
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
        if (text.IsEmpty || scale <= 0f) return;

        float advance = BitmapFont8x8.GlyphSize * scale;
        float lineHeight = (BitmapFont8x8.GlyphSize + 2) * scale;
        float cursorX = position.X;
        float cursorY = position.Y;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r') continue;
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
                    UseFontSentinel,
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

    /// <inheritdoc />
    public void Execute(RenderGraphContext context)
    {
        EnsureGpuResources();

        int quadCount = _quadCount;
        int batchCount = _batchCount;
        QuadsDrawnLastFrame = quadCount;

        if (quadCount == 0)
        {
            return;
        }

        RhiTextureHandle backBuffer = context.GetTexture(_backBuffer);
        if (!backBuffer.IsValid)
        {
            _quadCount = 0;
            _batchCount = 0;
            return;
        }

        uint width = context.Renderer.Options.Width;
        uint height = context.Renderer.Options.Height;
        if (width == 0 || height == 0)
        {
            _quadCount = 0;
            _batchCount = 0;
            return;
        }

        int slot = (int)(context.FrameIndex % 3UL);
        RhiBufferHandle vb = _vertexBuffers[slot];
        _device.UploadBufferData<UiVertex>(vb, _vertices.AsSpan(0, quadCount * 4));

        IRhiCommandList cmd = context.CommandList;
        _rtScratch[0] = backBuffer;
        cmd.SetRenderTargets(_rtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RhiViewport(0, 0, width, height));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)width, (int)height));
        cmd.SetPipeline(_pipeline);
        cmd.SetVertexBuffer(0, vb, (uint)Unsafe.SizeOf<UiVertex>());
        cmd.SetIndexBuffer(_indexBuffer, RhiFormat.R32_UInt);

        uint invWidthBits = BitConverter.SingleToUInt32Bits(1.0f / width);
        uint invHeightBits = BitConverter.SingleToUInt32Bits(1.0f / height);

        for (int b = 0; b < batchCount; b++)
        {
            ref readonly DrawBatch batch = ref _batches[b];
            RhiTextureHandle tex = ResolveBatchTexture(batch.Texture);
            uint bindlessIdx = _device.GetBindlessIndex(tex).Index;

            _rootConstScratch[0] = bindlessIdx;
            _rootConstScratch[1] = invWidthBits;
            _rootConstScratch[2] = invHeightBits;
            _rootConstScratch[3] = 0u;

            cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 4));
            cmd.SetTexture(0, tex);
            cmd.DrawIndexedInstanced((uint)(batch.QuadCount * 6), 1, (uint)(batch.StartQuad * 6), 0, 0);
        }

        _quadCount = 0;
        _batchCount = 0;
        DroppedQuadsLastFrame = 0;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (!_gpuInitialized) return;
        _device.WaitIdle();

        for (int i = 0; i < _vertexBuffers.Length; i++)
        {
            if (_vertexBuffers[i].IsValid) _device.DestroyBuffer(_vertexBuffers[i]);
        }
        if (_indexBuffer.IsValid) _device.DestroyBuffer(_indexBuffer);
        if (_whiteTexture.IsValid) _device.DestroyTexture(_whiteTexture);
        if (_fontTexture.IsValid) _device.DestroyTexture(_fontTexture);
        if (_pipeline.IsValid) _device.DestroyPipeline(_pipeline);
    }

    private static readonly RhiTextureHandle UseFontSentinel = new(uint.MaxValue);

    private RhiTextureHandle ResolveBatchTexture(RhiTextureHandle handle)
    {
        if (handle.Value == UseFontSentinel.Value) return _fontTexture;
        if (!handle.IsValid) return _whiteTexture;
        return handle;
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
            _batches[_batchCount++] = new DrawBatch
            {
                Texture = texture,
                StartQuad = _quadCount,
                QuadCount = 1
            };
        }

        _quadCount++;
    }

    private void EnsureGpuResources()
    {
        if (_gpuInitialized) return;

        // 1. 1x1 opaque white texture for solid DrawRect calls
        _whiteTexture = _device.CreateTexture(new RhiTextureDesc(
            1, 1, RhiFormat.R8G8B8A8_UNorm, RhiTextureUsage.ShaderResource | RhiTextureUsage.CopyDst, DebugName: "UiWhite1x1"));
        Span<byte> whitePixel = [255, 255, 255, 255];
        _device.UploadTexture2D(_whiteTexture, whitePixel, 1, 1);

        // 2. Embedded 8x8 bitmap font atlas
        byte[] fontRgba = BitmapFont8x8.BuildAtlasRgba();
        _fontTexture = _device.CreateTexture(new RhiTextureDesc(
            BitmapFont8x8.AtlasWidth,
            BitmapFont8x8.AtlasHeight,
            RhiFormat.R8G8B8A8_UNorm,
            RhiTextureUsage.ShaderResource | RhiTextureUsage.CopyDst,
            DebugName: "UiBitmapFont8x8"));
        _device.UploadTexture2D(_fontTexture, fontRgba, BitmapFont8x8.AtlasWidth, BitmapFont8x8.AtlasHeight);

        // 3. Triple-buffered upload vertex ring + static quad index buffer
        ulong vbBytes = (ulong)(MaxQuads * 4 * Unsafe.SizeOf<UiVertex>());
        for (int i = 0; i < 3; i++)
        {
            _vertexBuffers[i] = _device.CreateBuffer(new RhiBufferDesc(
                vbBytes, RhiBufferUsage.Vertex, RhiHeapType.Upload, DebugName: $"UiOverlayVB_{i}"));
        }

        var indices = new uint[MaxQuads * 6];
        for (int q = 0; q < MaxQuads; q++)
        {
            uint v = (uint)(q * 4);
            int idx = q * 6;
            indices[idx + 0] = v + 0;
            indices[idx + 1] = v + 1;
            indices[idx + 2] = v + 2;
            indices[idx + 3] = v + 0;
            indices[idx + 4] = v + 2;
            indices[idx + 5] = v + 3;
        }

        _indexBuffer = _device.CreateBuffer(new RhiBufferDesc(
            (ulong)(indices.Length * sizeof(uint)),
            RhiBufferUsage.Index | RhiBufferUsage.CopyDst,
            RhiHeapType.Default,
            DebugName: "UiOverlayIB"));
        _device.UploadBufferData<uint>(_indexBuffer, indices);

        // 4. Alpha-blended 2D UI graphics pipeline
        var uiVs = _compiler.Compile(new ShaderCompileRequest("AibouUiVS", BuiltInShaders.UiOverlayHlsl, "UiVS", ShaderStage.Vertex));
        var uiPs = _compiler.Compile(new ShaderCompileRequest("AibouUiPS", BuiltInShaders.UiOverlayHlsl, "UiPS", ShaderStage.Pixel));

        var layout = new RhiVertexElement[]
        {
            new("POSITION", 0, RhiVertexFormat.Float2, 0),
            new("TEXCOORD", 0, RhiVertexFormat.Float2, 8),
            new("COLOR", 0, RhiVertexFormat.Float4, 16)
        };

        _pipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = uiVs.Bytecode,
            PixelShaderBytecode = uiPs.Bytecode,
            VertexLayout = layout,
            ColorTargetFormats = [_device.BackBufferFormat],
            DepthTargetFormat = RhiFormat.Unknown,
            CullMode = RhiCullMode.None,
            BlendMode = RhiBlendMode.AlphaBlend,
            DepthMode = RhiDepthMode.Disabled,
            Stencil = RhiStencilDesc.Disabled,
            VertexEntryPoint = "UiVS",
            PixelEntryPoint = "UiPS",
            DebugName = "UiOverlayAlphaBlendPSO"
        });

        _gpuInitialized = true;
    }

    private struct DrawBatch
    {
        public RhiTextureHandle Texture;
        public int StartQuad;
        public int QuadCount;
    }
}
