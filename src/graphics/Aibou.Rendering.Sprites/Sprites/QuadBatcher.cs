using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.Shaders.Generated;

namespace Aibou.Rendering.Sprites;

/// <summary>
/// Shared GPU quad-batching resource owner used by both the UI overlay and <see cref="Passes.SpriteBatchPass"/>.
/// Manages the triple-buffered upload vertex ring, static quad index buffer, 1x1 white texture, 8x8 bitmap font atlas, and cached blend pipelines.
/// </summary>
internal sealed class QuadBatcher : IDisposable
{
    private const int VertexUploadBufferCount = 3;
    private const int RootConstantWordCount = 8;
    private const int WhitePixelBytes = 4;

    private readonly IRHIDevice _device;
    private readonly IShaderCompiler _compiler;
    private readonly int _capacity;
    private readonly RHIBufferHandle[] _vertexBuffers = new RHIBufferHandle[VertexUploadBufferCount];
    private readonly Dictionary<(RHIFormat Format, RHIBlendDesc Blend, bool IntegerIndices), RHIPipelineHandle> _pipelines = new();
    private readonly RHITextureHandle[] _rtScratch = new RHITextureHandle[1];
    private readonly uint[] _rootConstScratch = new uint[RootConstantWordCount];

    private RHIBufferHandle _indexBuffer;
    private RHITextureHandle _whiteTexture;
    private RHITextureHandle _fontTexture;
    private byte[]? _vsBytecode;
    private byte[]? _psBytecode;
    private byte[]? _uintPsBytecode;
    private string _vsEntry = string.Empty;
    private string _psEntry = string.Empty;
    private string _pipelinePrefix = string.Empty;
    private bool _initialized;
    private bool _disposed;

    public static readonly RHITextureHandle FontTextureSentinel = new(uint.MaxValue - 1);

    public int Capacity => _capacity;
    public RHITextureHandle WhiteTexture => _whiteTexture;
    public RHITextureHandle FontTexture => _fontTexture;
    /// <summary>Default backbuffer format for sprite pipelines.</summary>
    public RHIFormat TargetFormat => _device.BackBufferFormat;

    public QuadBatcher(IRHIDevice device, IShaderCompiler compiler, int capacity)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(compiler);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _device = device;
        _compiler = compiler;
        _capacity = capacity;
    }

    public void EnsureInitialized(
        ShaderCompileRequest vertexRequest,
        ShaderCompileRequest pixelRequest,
        string pipelinePrefix)
    {
        if (_initialized)
        {
            return;
        }

        ulong vertexBufferSize = (ulong)(_capacity * 4 * Unsafe.SizeOf<QuadVertex>());
        for (int i = 0; i < _vertexBuffers.Length; i++)
        {
            _vertexBuffers[i] = _device.CreateBuffer(new RHIBufferDesc(
                vertexBufferSize,
                RHIBufferUsage.Vertex,
                RHIHeapType.Upload,
                DebugName: $"{pipelinePrefix}_VB_{i}"));
        }

        uint[] indices = new uint[_capacity * 6];
        for (uint q = 0; q < (uint)_capacity; q++)
        {
            uint v = q * 4;
            uint idx = q * 6;
            indices[idx + 0] = v + 0;
            indices[idx + 1] = v + 1;
            indices[idx + 2] = v + 2;
            indices[idx + 3] = v + 0;
            indices[idx + 4] = v + 2;
            indices[idx + 5] = v + 3;
        }

        _indexBuffer = _device.CreateBuffer(new RHIBufferDesc(
            (ulong)indices.Length * sizeof(uint),
            RHIBufferUsage.Index | RHIBufferUsage.CopyDst,
            RHIHeapType.Default,
            DebugName: $"{pipelinePrefix}_IB"));
        _device.UploadBufferData<uint>(_indexBuffer, indices);

        _whiteTexture = _device.CreateTexture(new RHITextureDesc(
            1, 1, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst, DebugName: $"{pipelinePrefix}_White1x1"));
        Span<byte> whitePixel = stackalloc byte[WhitePixelBytes] { 255, 255, 255, 255 };
        _device.UploadTexture2D(_whiteTexture, whitePixel, 1, 1);

        _fontTexture = _device.CreateTexture(new RHITextureDesc(
            SpriteFontAtlas.AtlasWidth,
            SpriteFontAtlas.AtlasHeight,
            RHIFormat.R8G8B8A8_UNorm,
            RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst,
            DebugName: $"{pipelinePrefix}_FontAtlas8x8"));
        _device.UploadTexture2D(_fontTexture, SpriteFontAtlas.BuildAtlasRgba(), SpriteFontAtlas.AtlasWidth, SpriteFontAtlas.AtlasHeight);

        ShaderCompileResult vs = _compiler.Compile(vertexRequest);
        ShaderCompileResult ps = _compiler.Compile(pixelRequest);

        _vsBytecode = vs.Bytecode;
        _psBytecode = ps.Bytecode;
        _vsEntry = vertexRequest.EntryPoint;
        _psEntry = pixelRequest.EntryPoint;
        _pipelinePrefix = pipelinePrefix;
        _initialized = true;
    }

    public RHIPipelineHandle GetOrCreatePipeline(RHIBlendMode blendMode) =>
        GetOrCreatePipeline(_device.BackBufferFormat, RHIBlendDesc.FromMode(blendMode));

    public RHIPipelineHandle GetOrCreatePipeline(RHIBlendDesc blendDesc) =>
        GetOrCreatePipeline(_device.BackBufferFormat, blendDesc);

    public void InvalidatePipelinesForFormat(RHIFormat format)
    {
        foreach (var entry in _pipelines)
        {
            if (entry.Key.Format == format && entry.Value.IsValid)
            {
                _device.DestroyPipeline(entry.Value);
            }
        }
        foreach (var key in _pipelines.Keys.Where(key => key.Format == format).ToArray())
        {
            _pipelines.Remove(key);
        }
    }

    public RHIPipelineHandle GetOrCreatePipeline(RHIFormat targetFormat, RHIBlendDesc blendDesc,
        bool integerIndices = false)
    {
        var key = (targetFormat, blendDesc, integerIndices);
        ref RHIPipelineHandle existing = ref CollectionsMarshal.GetValueRefOrNullRef(_pipelines, key);
        if (!Unsafe.IsNullRef(ref existing) && existing.IsValid)
        {
            return existing;
        }

        if (integerIndices && _uintPsBytecode is null)
        {
            _uintPsBytecode = _compiler.Compile(
                SpriteShaderRequests.SpriteBatchUInt(_device.ShaderTarget)).Bytecode;
        }
        RHIVertexElement[] layout =
        [
            new("POSITION", 0, RHIVertexFormat.Float2, 0),
            new("TEXCOORD", 0, RHIVertexFormat.Float2, 8),
            new("COLOR", 0, RHIVertexFormat.Float4, 16)
        ];

        RHIPipelineHandle pso = _device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = _vsBytecode!,
            PixelShaderBytecode = integerIndices ? _uintPsBytecode! : _psBytecode!,
            VertexLayout = layout,
            VertexStrideBytes = (uint)Unsafe.SizeOf<QuadVertex>(),
            ColorTargetFormats = [targetFormat],
            DepthTargetFormat = RHIFormat.Unknown,
            CullMode = RHICullMode.None,
            BlendState = blendDesc,
            DepthMode = RHIDepthMode.Disabled,
            Stencil = RHIStencilDesc.Disabled,
            VertexEntryPoint = _vsEntry,
            PixelEntryPoint = integerIndices ? "SpriteUIntPS" : _psEntry,
            DebugName = $"{_pipelinePrefix}_PSO_{targetFormat}_{blendDesc.ColorOp}"
        });
        _pipelines[key] = pso;
        return pso;
    }

    public void UploadAndBindFrame(
        IRHICommandList cmd,
        ulong frameIndex,
        ReadOnlySpan<QuadVertex> vertices,
        RHITextureHandle backBuffer,
        uint width,
        uint height)
    {
        RHIBufferHandle vb = _vertexBuffers[(int)(frameIndex % (ulong)_vertexBuffers.Length)];
        _device.UploadBufferData(vb, vertices);

        _rtScratch[0] = backBuffer;
        cmd.SetRenderTargets(_rtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RHIViewport(0, 0, width, height));
        cmd.SetScissor(new RHIScissorRect(0, 0, (int)width, (int)height));
        cmd.SetVertexBuffer(0, vb, (uint)Unsafe.SizeOf<QuadVertex>());
        cmd.SetIndexBuffer(_indexBuffer, RHIFormat.R32_UInt);
    }

    /// <summary>Draws a non-indexed sprite segment.</summary>
    public void DrawSegment(IRHICommandList cmd, RHITextureHandle texture, uint invWidthBits,
        uint invHeightBits, uint samplerMode, int startQuad, int quadCount) =>
        DrawSegment(cmd, texture, default, false, invWidthBits, invHeightBits, samplerMode, startQuad, quadCount);

    public void DrawSegment(
        IRHICommandList cmd,
        RHITextureHandle texture,
        RHITextureHandle palette,
        bool integerIndices,
        uint invWidthBits,
        uint invHeightBits,
        uint samplerMode,
        int startQuad,
        int quadCount,
        int paletteRow = 0,
        byte paletteIndexOffset = 0,
        bool index0Transparent = true,
        byte paletteCycleStart = 0,
        ushort paletteCycleLength = 256)
    {
        RHITextureHandle resolvedTex = texture == FontTextureSentinel
            ? _fontTexture
            : (texture.IsValid ? texture : _whiteTexture);

        uint bindlessIdx = _device.GetBindlessIndex(resolvedTex).Index;
        _rootConstScratch[0] = bindlessIdx;
        _rootConstScratch[1] = invWidthBits;
        _rootConstScratch[2] = invHeightBits;
        uint paletteIndex = palette.IsValid ? _device.GetBindlessIndex(palette).Index : 0u;
        _rootConstScratch[3] = (samplerMode & 7u) |
            (palette.IsValid ? (paletteIndex & 0x07ffffffu) << 3 | 0x40000000u : 0u) |
            (integerIndices && palette.IsValid ? 0x80000000u : 0u);
        _rootConstScratch[4] = (uint)Math.Max(paletteRow, 0);
        _rootConstScratch[5] = paletteIndexOffset;
        _rootConstScratch[6] = index0Transparent ? 1u : 0u;
        _rootConstScratch[7] = (uint)paletteCycleStart | ((uint)paletteCycleLength << 8);

        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 8));
        cmd.SetTexture(0, resolvedTex);
        if (palette.IsValid)
        {
            cmd.SetTexture(2, palette);
        }

        cmd.DrawIndexedInstanced((uint)(quadCount * 6), 1, (uint)(startQuad * 6), 0, 0);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!_initialized)
        {
            return;
        }

        _device.WaitIdle();

        foreach (RHIPipelineHandle pso in _pipelines.Values)
        {
            if (pso.IsValid)
            {
                _device.DestroyPipeline(pso);
            }
        }
        _pipelines.Clear();

        if (_fontTexture.IsValid)
        {
            _device.DestroyTexture(_fontTexture);
        }

        if (_whiteTexture.IsValid)
        {
            _device.DestroyTexture(_whiteTexture);
        }

        if (_indexBuffer.IsValid)
        {
            _device.DestroyBuffer(_indexBuffer);
        }

        for (int i = 0; i < _vertexBuffers.Length; i++)
        {
            if (_vertexBuffers[i].IsValid)
            {
                _device.DestroyBuffer(_vertexBuffers[i]);
            }
        }
    }
}
