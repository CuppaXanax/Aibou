using System.Runtime.CompilerServices;
using Aibou.Drawing;
using Aibou.Core.Math;
using Aibou.RHI;
using Aibou.Shaders;

namespace Aibou.Drawing.Gpu;

/// <summary>First-party GPU drawing device using the RHI and generated shader modules.</summary>
public sealed class GpuDrawingDevice : IDrawingDevice
{
    internal const int MaximumVertices = 65536;
    internal const int MaximumIndices = 98304;
    private readonly IShaderCompiler _compiler;
    private readonly Dictionary<(RHIFormat Format, DrawingBlendMode Mode), RHIPipelineHandle> _pipelines = [];
    private readonly DrawingQuadVertex[] _vertices = new DrawingQuadVertex[MaximumVertices];
    private readonly uint[] _indices = new uint[MaximumIndices];
    private readonly RHITextureHandle _fallbackTexture;
    private readonly RHIBufferHandle[] _vertexBuffers;
    private readonly RHIBufferHandle[] _indexBuffers;
    internal GpuGlyphAtlas GlyphAtlas { get; }
    internal int MsdfGeneratorVersion { get; private set; }
    private Func<IDrawingFontFace, uint, DrawingFontVariations, DrawingGlyphRaster?>? _msdfGenerator;
    private GpuDrawingCanvas? _replayCanvas;
    private int _nextUploadSlot;
    private bool _disposed;

    /// <summary>Creates a GPU drawing device backed by the generated fill shader.</summary>
    public GpuDrawingDevice(IRHIDevice device, IShaderCompiler compiler)
        : this(device, compiler, uploadSlots: 3)
    {
    }

    /// <summary>Creates a drawing device with a fixed ring of independent vertex/index upload pairs.</summary>
    /// <param name="device">Borrowed RHI device.</param>
    /// <param name="compiler">Borrowed shader compiler.</param>
    /// <param name="uploadSlots">At least the maximum number of canvases across all in-flight frames.
    /// Each BeginDraw or DrawDisplayList advances the ring, including multiple draws in one frame.</param>
    public GpuDrawingDevice(IRHIDevice device, IShaderCompiler compiler, int uploadSlots)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(compiler);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(uploadSlots);
        _vertexBuffers = new RHIBufferHandle[uploadSlots];
        _indexBuffers = new RHIBufferHandle[uploadSlots];
        Device = device;
        _compiler = compiler;
        GlyphAtlas = new GpuGlyphAtlas(device);
        try
        {
            _fallbackTexture = Device.CreateTexture(new RHITextureDesc(
                1,
                1,
                RHIFormat.R8G8B8A8_UNorm,
                RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst,
                DebugName: "DrawingFallbackTexture"));
            Device.UploadTextureRegion2D(_fallbackTexture, [255, 255, 255, 255], 0, 0, 1, 1, 4);
            for (int i = 0; i < _vertexBuffers.Length; i++)
            {
                _vertexBuffers[i] = CreateVertexBuffer();
                _indexBuffers[i] = CreateIndexBuffer();
            }
        }
        catch
        {
            if (_fallbackTexture.IsValid)
            {
                Device.DestroyTexture(_fallbackTexture);
            }

            foreach (RHIBufferHandle buffer in _vertexBuffers)
            {
                if (buffer.IsValid)
                {
                    Device.DestroyBuffer(buffer);
                }
            }

            foreach (RHIBufferHandle buffer in _indexBuffers)
            {
                if (buffer.IsValid)
                {
                    Device.DestroyBuffer(buffer);
                }
            }

            throw;
        }
    }

    /// <summary>Gets the underlying RHI device.</summary>
    public IRHIDevice Device { get; }
    internal RHITextureHandle FallbackTexture => _fallbackTexture;

    /// <summary>Gets or sets the optional display-list path geometry cache used during replay.</summary>
    public DrawingDisplayListCache? DisplayListCache { get; set; }
    /// <summary>Gets the bounded glyph-outline cache used during text drawing.</summary>
    public DrawingGlyphCache GlyphCache { get; } = new();

    /// <summary>Gets or sets the optional canonical 48-pixel-per-em MSDF rasterizer for scalable glyphs.</summary>
    /// <remarks>The returned RGBA raster is cached independently of run size; its origin and dimensions scale with font size.</remarks>
    public Func<IDrawingFontFace, uint, DrawingFontVariations, DrawingGlyphRaster?>? MsdfGenerator
    {
        get => _msdfGenerator;
        set
        {
            ThrowIfDisposed();
            if (ReferenceEquals(_msdfGenerator, value))
            {
                return;
            }

            _msdfGenerator = value;
            MsdfGeneratorVersion = unchecked(MsdfGeneratorVersion + 1);
        }
    }

    /// <inheritdoc />
    public IDrawingTarget CreateTarget(int width, int height, DrawingPixelFormat format = DrawingPixelFormat.Rgba8Unorm,
        DrawingAlphaMode alphaMode = DrawingAlphaMode.Premultiplied)
    {
        ThrowIfDisposed();
        ValidateSize(width, height);
        RHITextureHandle texture = Device.CreateTexture(new RHITextureDesc(
            (uint)width, (uint)height, ToRHIFormat(format),
            RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource | RHITextureUsage.CopySrc,
            DebugName: "DrawingTarget"));
        return new GpuDrawingTarget(this, texture, width, height, true, format, alphaMode);
    }

    /// <summary>Wraps a compatible externally-owned render texture.</summary>
    public GpuDrawingTarget WrapTexture(RHITextureHandle texture, int width, int height,
        DrawingPixelFormat format = DrawingPixelFormat.Rgba8Unorm,
        DrawingAlphaMode alphaMode = DrawingAlphaMode.Premultiplied)
    {
        ThrowIfDisposed();
        ValidateSize(width, height);
        if (!texture.IsValid)
        {
            throw new ArgumentException("A valid texture handle is required.", nameof(texture));
        }

        return new GpuDrawingTarget(this, texture, width, height, false, format, alphaMode);
    }

    /// <inheritdoc />
    public IDrawingImage CreateImage(int width, int height, DrawingPixelFormat format, DrawingAlphaMode alphaMode,
        ReadOnlySpan<byte> pixels = default, int rowStrideBytes = 0)
    {
        ThrowIfDisposed();
        ValidateSize(width, height);
        int bytesPerPixel = format == DrawingPixelFormat.A8Unorm ? 1 : 4;
        int tightStride = checked(width * bytesPerPixel);
        if (rowStrideBytes == 0)
        {
            rowStrideBytes = tightStride;
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(rowStrideBytes, tightStride);
        if (!pixels.IsEmpty && pixels.Length < checked(rowStrideBytes * height))
        {
            throw new ArgumentException("Pixel data is shorter than the requested dimensions and row stride.", nameof(pixels));
        }

        RHITextureHandle texture = Device.CreateTexture(new RHITextureDesc(
            (uint)width, (uint)height, ToRHIFormat(format),
            RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst,
            DebugName: "DrawingImage"));
        GpuDrawingImage image = new(Device, texture, width, height, true, format, alphaMode);
        if (!pixels.IsEmpty)
        {
            if (alphaMode == DrawingAlphaMode.Premultiplied || bytesPerPixel == 1)
            {
                Device.UploadTextureRegion2D(texture, pixels, 0, 0, (uint)width, (uint)height, (uint)rowStrideBytes);
            }
            else
            {
                byte[] premultiplied = new byte[checked(tightStride * height)];
                for (int y = 0; y < height; y++)
                {
                    ReadOnlySpan<byte> sourceRow = pixels.Slice(y * rowStrideBytes, tightStride);
                    Span<byte> destinationRow = premultiplied.AsSpan(y * tightStride, tightStride);
                    for (int x = 0; x < width; x++)
                    {
                        int offset = x * 4;
                        byte alpha = sourceRow[offset + 3];
                        destinationRow[offset] = (byte)((sourceRow[offset] * alpha + 127) / 255);
                        destinationRow[offset + 1] = (byte)((sourceRow[offset + 1] * alpha + 127) / 255);
                        destinationRow[offset + 2] = (byte)((sourceRow[offset + 2] * alpha + 127) / 255);
                        destinationRow[offset + 3] = alpha;
                    }
                }
                Device.UploadTextureRegion2D(texture, premultiplied, 0, 0, (uint)width, (uint)height, (uint)tightStride);
            }
        }
        return image;
    }

    /// <summary>Replays and submits a retained display list using device-owned, reusable recording storage.</summary>
    public void DrawDisplayList(IDrawingTarget target, DrawingDisplayList displayList)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(displayList);
        GpuDrawingTarget destination = RequireTarget(target);
        GpuDrawingCanvas? canvas = _replayCanvas;
        _replayCanvas = null;
        if (canvas is null)
        {
            canvas = BeginDraw(destination);
        }
        else
        {
            canvas.RestartReplay(destination);
        }

        using (canvas)
        {
            canvas.DrawDisplayList(displayList);
        }
        _replayCanvas = canvas;
    }

    /// <summary>Begins drawing with a command list owned and submitted by the canvas.</summary>
    public GpuDrawingCanvas BeginDraw(IDrawingTarget target)
    {
        ThrowIfDisposed();
        GpuDrawingTarget gpuTarget = RequireTarget(target);
        return new GpuDrawingCanvas(this, gpuTarget, Device.AcquireCommandList(RHIQueueType.Graphics), true);
    }

    IDrawingCanvas IDrawingDevice.BeginDraw(IDrawingTarget target) => BeginDraw(target);

    /// <summary>Begins drawing into a caller-owned command list without submitting it.</summary>
    public GpuDrawingCanvas BeginDraw(IDrawingTarget target, IRHICommandList externalCommandList)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(externalCommandList);
        if (externalCommandList.QueueType != RHIQueueType.Graphics)
        {
            throw new ArgumentException("A graphics command list is required.", nameof(externalCommandList));
        }

        return new GpuDrawingCanvas(this, RequireTarget(target), externalCommandList, false);
    }

    private RHIBufferHandle CreateVertexBuffer() =>
        Device.CreateBuffer(new RHIBufferDesc((ulong)MaximumVertices * (uint)Unsafe.SizeOf<DrawingQuadVertex>(),
            RHIBufferUsage.Vertex, RHIHeapType.Upload, DebugName: "DrawingVertices"));

    private RHIBufferHandle CreateIndexBuffer() =>
        Device.CreateBuffer(new RHIBufferDesc((ulong)MaximumIndices * sizeof(uint),
            RHIBufferUsage.Index, RHIHeapType.Upload, DebugName: "DrawingIndices"));

    internal (DrawingQuadVertex[] Vertices, uint[] Indices, RHIBufferHandle VertexBuffer, RHIBufferHandle IndexBuffer)
        AcquireUploadBuffers()
    {
        int slot = _nextUploadSlot;
        _nextUploadSlot = (_nextUploadSlot + 1) % _vertexBuffers.Length;
        return (_vertices, _indices, _vertexBuffers[slot], _indexBuffers[slot]);
    }

    internal RHIPipelineHandle GetPipeline(RHIFormat format, DrawingBlendMode mode)
    {
        var key = (format, mode);
        if (_pipelines.TryGetValue(key, out RHIPipelineHandle cached) && cached.IsValid)
        {
            return cached;
        }

        RHIBlendDesc blend = mode switch
        {
            DrawingBlendMode.Source => RHIBlendDesc.Opaque,
            DrawingBlendMode.DestinationIn or DrawingBlendMode.DestinationOut => new RHIBlendDesc
            {
                Enabled = true,
                SrcColor = RHIBlendFactor.Zero,
                SrcAlpha = RHIBlendFactor.Zero,
                DstColor = mode == DrawingBlendMode.DestinationIn ? RHIBlendFactor.SrcAlpha : RHIBlendFactor.InvSrcAlpha,
                DstAlpha = mode == DrawingBlendMode.DestinationIn ? RHIBlendFactor.SrcAlpha : RHIBlendFactor.InvSrcAlpha
            },
            DrawingBlendMode.Additive => RHIBlendDesc.Additive,
            DrawingBlendMode.Multiply => RHIBlendDesc.Multiply,
            _ => RHIBlendDesc.PremultipliedAlpha
        };
        var module = DrawingFillShader.Module;
        var vertex = ShaderEntryCompiler.CreateTypedCompileRequest(module, Device.ShaderTarget,
            module.FindEntry(nameof(DrawingFillShader.FillVS))!, null, null, Device);
        var pixel = ShaderEntryCompiler.CreateTypedCompileRequest(module, Device.ShaderTarget,
            module.FindEntry(nameof(DrawingFillShader.FillPS))!, null, null, Device);
        RHIShaderLayout layout = ShaderResourceLayout.Link(module.Contract!,
            [module.FindEntry(vertex.EntryPoint)!, module.FindEntry(pixel.EntryPoint)!]);
        RHIPipelineHandle pipeline = Device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = _compiler.Compile(vertex).Bytecode,
            PixelShaderBytecode = _compiler.Compile(pixel).Bytecode,
            VertexEntryPoint = vertex.EntryPoint,
            PixelEntryPoint = pixel.EntryPoint,
            ShaderLayout = layout,
            VertexLayout =
            [
                new RHIVertexElement("POSITION", 0, RHIVertexFormat.Float2, 0),
                new RHIVertexElement("TEXCOORD", 0, RHIVertexFormat.Float2, 8),
                new RHIVertexElement("COLOR", 0, RHIVertexFormat.Float4, 16)
            ],
            VertexStrideBytes = (uint)Unsafe.SizeOf<DrawingQuadVertex>(),
            ColorTargetFormats = [format],
            DepthTargetFormat = RHIFormat.Unknown,
            CullMode = RHICullMode.None,
            BlendState = blend,
            DepthMode = RHIDepthMode.Disabled,
            Stencil = RHIStencilDesc.Disabled,
            DebugName = "DrawingFill"
        });
        _pipelines[key] = pipeline;
        return pipeline;
    }

    internal static RHIFormat ToRHIFormat(DrawingPixelFormat format) => format switch
    {
        DrawingPixelFormat.Rgba8UnormSrgb => RHIFormat.R8G8B8A8_UNorm_Srgb,
        DrawingPixelFormat.Bgra8Unorm => RHIFormat.B8G8R8A8_UNorm,
        DrawingPixelFormat.A8Unorm => RHIFormat.R8_UNorm,
        _ => RHIFormat.R8G8B8A8_UNorm
    };

    internal static GpuDrawingTarget RequireTarget(IDrawingTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target as GpuDrawingTarget ?? throw new ArgumentException("The target must be backed by this GPU drawing device.", nameof(target));
    }

    private static void ValidateSize(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _replayCanvas?.Dispose();
        _replayCanvas = null;
        GlyphCache.Dispose();
        GlyphAtlas.Dispose();
        foreach (RHIPipelineHandle pipeline in _pipelines.Values)
        {
            Device.DestroyPipeline(pipeline);
        }

        _pipelines.Clear();
        foreach (RHIBufferHandle buffer in _vertexBuffers)
        {
            Device.DestroyBuffer(buffer);
        }

        foreach (RHIBufferHandle buffer in _indexBuffers)
        {
            Device.DestroyBuffer(buffer);
        }

        Device.DestroyTexture(_fallbackTexture);
    }
}
