using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.UI;
using Aibou.Rhi;
using Aibou.Shaders.Generated;

namespace Aibou.Rendering.Sprites;

/// <summary>
/// Shared GPU quad-batching resource owner used by both <see cref="Passes.UiOverlayPass"/> and <see cref="Passes.SpriteBatchPass"/>.
/// Manages the triple-buffered upload vertex ring, static quad index buffer, 1x1 white texture, 8x8 bitmap font atlas, and cached blend pipelines.
/// </summary>
internal sealed class QuadBatcher : IDisposable
{
    private readonly IRhiDevice _device;
    private readonly IShaderCompiler _compiler;
    private readonly int _capacity;
    private readonly RhiBufferHandle[] _vertexBuffers = new RhiBufferHandle[3];
    private readonly Dictionary<(RhiFormat Format, RhiBlendDesc Blend, bool IntegerIndices), RhiPipelineHandle> _pipelines = new();
    private readonly RhiTextureHandle[] _rtScratch = new RhiTextureHandle[1];
    private readonly uint[] _rootConstScratch = new uint[8];

    private RhiBufferHandle _indexBuffer;
    private RhiTextureHandle _whiteTexture;
    private RhiTextureHandle _fontTexture;
    private byte[]? _vsBytecode;
    private byte[]? _psBytecode;
    private byte[]? _uintPsBytecode;
    private string _vsEntry = string.Empty;
    private string _psEntry = string.Empty;
    private string _pipelinePrefix = string.Empty;
    private bool _initialized;
    private bool _disposed;

    public static readonly RhiTextureHandle FontTextureSentinel = new(uint.MaxValue - 1);

    public int Capacity => _capacity;
    public RhiTextureHandle WhiteTexture => _whiteTexture;
    public RhiTextureHandle FontTexture => _fontTexture;
    /// <summary>Default backbuffer format for sprite pipelines.</summary>
    public RhiFormat TargetFormat => _device.BackBufferFormat;

    public QuadBatcher(IRhiDevice device, IShaderCompiler compiler, int capacity)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(compiler);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _device = device;
        _compiler = compiler;
        _capacity = capacity;
    }

    public void EnsureInitialized(
        string vsShaderName,
        string psShaderName,
        string hlslSource,
        string vsEntry,
        string psEntry,
        string pipelinePrefix)
    {
        if (_initialized)
        {
            return;
        }

        ulong vertexBufferSize = (ulong)(_capacity * 4 * Unsafe.SizeOf<UiVertex>());
        for (int i = 0; i < _vertexBuffers.Length; i++)
        {
            _vertexBuffers[i] = _device.CreateBuffer(new RhiBufferDesc(
                vertexBufferSize,
                RhiBufferUsage.Vertex,
                RhiHeapType.Upload,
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

        _indexBuffer = _device.CreateBuffer(new RhiBufferDesc(
            (ulong)indices.Length * sizeof(uint),
            RhiBufferUsage.Index | RhiBufferUsage.CopyDst,
            RhiHeapType.Default,
            DebugName: $"{pipelinePrefix}_IB"));
        _device.UploadBufferData<uint>(_indexBuffer, indices);

        _whiteTexture = _device.CreateTexture(new RhiTextureDesc(
            1, 1, RhiFormat.R8G8B8A8_UNorm, RhiTextureUsage.ShaderResource | RhiTextureUsage.CopyDst, DebugName: $"{pipelinePrefix}_White1x1"));
        Span<byte> whitePixel = stackalloc byte[4] { 255, 255, 255, 255 };
        _device.UploadTexture2D(_whiteTexture, whitePixel, 1, 1);

        _fontTexture = _device.CreateTexture(new RhiTextureDesc(
            BitmapFont8x8.AtlasWidth,
            BitmapFont8x8.AtlasHeight,
            RhiFormat.R8G8B8A8_UNorm,
            RhiTextureUsage.ShaderResource | RhiTextureUsage.CopyDst,
            DebugName: $"{pipelinePrefix}_FontAtlas8x8"));
        _device.UploadTexture2D(_fontTexture, BitmapFont8x8.BuildAtlasRgba(), BitmapFont8x8.AtlasWidth, BitmapFont8x8.AtlasHeight);

        ShaderCompileResult vs = _compiler.Compile(new ShaderCompileRequest(vsShaderName, hlslSource, vsEntry, ShaderStage.Vertex));
        ShaderCompileResult ps = _compiler.Compile(new ShaderCompileRequest(psShaderName, hlslSource, psEntry, ShaderStage.Pixel));

        _vsBytecode = vs.Bytecode;
        _psBytecode = ps.Bytecode;
        _vsEntry = vsEntry;
        _psEntry = psEntry;
        _pipelinePrefix = pipelinePrefix;
        _initialized = true;
    }

    public RhiPipelineHandle GetOrCreatePipeline(RhiBlendMode blendMode) =>
        GetOrCreatePipeline(_device.BackBufferFormat, RhiBlendDesc.FromMode(blendMode));

    public RhiPipelineHandle GetOrCreatePipeline(RhiBlendDesc blendDesc) =>
        GetOrCreatePipeline(_device.BackBufferFormat, blendDesc);

    public RhiPipelineHandle GetOrCreatePipeline(RhiFormat targetFormat, RhiBlendDesc blendDesc,
        bool integerIndices = false)
    {
        var key = (targetFormat, blendDesc, integerIndices);
        ref RhiPipelineHandle existing = ref CollectionsMarshal.GetValueRefOrNullRef(_pipelines, key);
        if (!Unsafe.IsNullRef(ref existing) && existing.IsValid)
        {
            return existing;
        }

        if (integerIndices && _uintPsBytecode is null)
        {
            var sources = new GeneratedShaderSourceProvider();
            if (!sources.TryReadSource("Hlsl/Passes/SpriteBatchUInt.hlsl", out string source))
            {
                throw new InvalidOperationException("The generated unsigned-index sprite shader is missing.");
            }

            _uintPsBytecode = _compiler.Compile(new ShaderCompileRequest(
                "AibouSpriteUIntPS", BuiltInShaders.SelectSource(_device, source, global::Aibou.Rendering.Shaders.BuiltIn.SpriteBatchUIntShader.Wgsl),
                "SpriteUIntPS", ShaderStage.Pixel)).Bytecode;
        }
        if (_compiler is ShaderVariantArchive archive && archive.IsVerificationMode &&
            (_vsBytecode!.Length == 0 || (integerIndices ? _uintPsBytecode!.Length == 0 : _psBytecode!.Length == 0)))
        {
            _pipelines[key] = default;
            return default;
        }

        RhiVertexElement[] layout =
        [
            new("POSITION", 0, RhiVertexFormat.Float2, 0),
            new("TEXCOORD", 0, RhiVertexFormat.Float2, 8),
            new("COLOR", 0, RhiVertexFormat.Float4, 16)
        ];

        RhiPipelineHandle pso = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = _vsBytecode!,
            PixelShaderBytecode = integerIndices ? _uintPsBytecode! : _psBytecode!,
            VertexLayout = layout,
            VertexStrideBytes = (uint)Unsafe.SizeOf<UiVertex>(),
            ColorTargetFormats = [targetFormat],
            DepthTargetFormat = RhiFormat.Unknown,
            CullMode = RhiCullMode.None,
            BlendState = blendDesc,
            DepthMode = RhiDepthMode.Disabled,
            Stencil = RhiStencilDesc.Disabled,
            VertexEntryPoint = _vsEntry,
            PixelEntryPoint = integerIndices ? "SpriteUIntPS" : _psEntry,
            DebugName = $"{_pipelinePrefix}_PSO_{targetFormat}_{blendDesc.ColorOp}"
        });
        _pipelines[key] = pso;
        return pso;
    }

    public void UploadAndBindFrame(
        IRhiCommandList cmd,
        ulong frameIndex,
        ReadOnlySpan<UiVertex> vertices,
        RhiTextureHandle backBuffer,
        uint width,
        uint height)
    {
        RhiBufferHandle vb = _vertexBuffers[(int)(frameIndex % (ulong)_vertexBuffers.Length)];
        _device.UploadBufferData(vb, vertices);

        _rtScratch[0] = backBuffer;
        cmd.SetRenderTargets(_rtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RhiViewport(0, 0, width, height));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)width, (int)height));
        cmd.SetVertexBuffer(0, vb, (uint)Unsafe.SizeOf<UiVertex>());
        cmd.SetIndexBuffer(_indexBuffer, RhiFormat.R32_UInt);
    }

    /// <summary>Draws a non-indexed sprite segment.</summary>
    public void DrawSegment(IRhiCommandList cmd, RhiTextureHandle texture, uint invWidthBits,
        uint invHeightBits, uint samplerMode, int startQuad, int quadCount) =>
        DrawSegment(cmd, texture, default, false, invWidthBits, invHeightBits, samplerMode, startQuad, quadCount);

    public void DrawSegment(
        IRhiCommandList cmd,
        RhiTextureHandle texture,
        RhiTextureHandle palette,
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
        RhiTextureHandle resolvedTex = texture == FontTextureSentinel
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

        foreach (RhiPipelineHandle pso in _pipelines.Values)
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
