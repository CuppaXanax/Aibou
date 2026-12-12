using System.Runtime.InteropServices;
using Aibou.Rhi;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Compact bit-packed representation of fixed-function rasterizer, blend, depth, stencil, and topology pipeline state.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct RenderStateKey : IEquatable<RenderStateKey>
{
    /// <summary>
    /// Stencil preset identifier indicating stencil testing is disabled.
    /// </summary>
    public const byte StencilPresetDisabled = 0;

    /// <summary>
    /// Stencil preset identifier for equal-reference stencil masking with read-only keep operations.
    /// </summary>
    public const byte StencilPresetTestEqual = 1;

    /// <summary>
    /// Stencil preset that writes the reference on depth pass.
    /// </summary>
    public const byte StencilPresetWrite = 2;

    /// <summary>
    /// Stencil preset that tests a selectable comparison and mask.
    /// </summary>
    public const byte StencilPresetTest = 3;

    /// <summary>
    /// Packed 32-bit render state bitfield (<c>cull:2 | blend:3 | depth:3 | stencilPreset:4 | colorWrite:1 | topology:2</c>).
    /// </summary>
    public readonly uint Packed;
    private readonly uint _stencilOptions;

    /// <summary>
    /// Initializes a new <see cref="RenderStateKey"/> from a pre-packed bitfield value.
    /// </summary>
    public RenderStateKey(uint packed)
    {
        Packed = packed;
        _stencilOptions = 0;
    }

    private RenderStateKey(uint packed, uint stencilOptions)
    {
        Packed = packed;
        _stencilOptions = stencilOptions;
    }

    /// <summary>
    /// Creates a depth-tested stencil write state for hair masking.
    /// </summary>
    /// <param name="writeMask">Bits written to the stencil buffer.</param>
    /// <returns>The stencil-writing render state.</returns>
    public static RenderStateKey CreateStencilWrite(byte writeMask) =>
        new(Create(RhiCullMode.Back, RhiBlendMode.Opaque, RhiDepthMode.ReadWriteLessEqual,
            StencilPresetWrite).Packed, (uint)writeMask << 8);

    /// <summary>
    /// Creates a stencil test state for drawing eyes through hair.
    /// </summary>
    /// <param name="func">Comparison against the per-material stencil reference.</param>
    /// <param name="readMask">Bits tested in the stencil buffer.</param>
    /// <param name="blend">Blend mode for the stencil-tested overlay.</param>
    /// <param name="depth">Depth mode for the stencil-tested overlay.</param>
    /// <returns>The stencil-testing render state.</returns>
    public static RenderStateKey CreateStencilTest(RhiCompareFunc func, byte readMask,
        RhiBlendMode blend = RhiBlendMode.Opaque, RhiDepthMode depth = RhiDepthMode.Disabled) =>
        new(Create(RhiCullMode.Back, blend, depth,
            StencilPresetTest).Packed, (uint)readMask | ((uint)func << 16));

    /// <summary>
    /// Replaces only the stencil state, preserving face culling, blending, depth, topology, and color writes.
    /// </summary>
    /// <param name="preset">The stencil preset to apply.</param>
    /// <param name="readMask">The bits used for a stencil comparison.</param>
    /// <param name="writeMask">The bits replaced by stencil writes.</param>
    /// <param name="compare">The comparison used by a stencil test.</param>
    /// <returns>A render state with unchanged non-stencil settings.</returns>
    public RenderStateKey WithStencil(byte preset, byte readMask = 0xFF, byte writeMask = 0xFF,
        RhiCompareFunc compare = RhiCompareFunc.Equal) =>
        new((Packed & ~(0xFu << 8)) | ((uint)(preset & 0xFu) << 8),
            preset switch
            {
                StencilPresetWrite => (uint)writeMask << 8,
                StencilPresetTest => readMask | ((uint)compare << 16),
                _ => 0u
            });

    /// <summary>
    /// Creates a <see cref="RenderStateKey"/> from individual fixed-function pipeline state values.
    /// </summary>
    public static RenderStateKey Create(
        RhiCullMode cull,
        RhiBlendMode blend,
        RhiDepthMode depth,
        byte stencilPreset = StencilPresetDisabled,
        bool colorWrite = true,
        RhiPrimitiveTopology topology = RhiPrimitiveTopology.TriangleList)
    {
        uint packed = ((uint)cull & 0x3u)
            | (((uint)blend & 0x7u) << 2)
            | (((uint)depth & 0x7u) << 5)
            | (((uint)stencilPreset & 0xFu) << 8)
            | ((colorWrite ? 1u : 0u) << 12)
            | (((uint)topology & 0x3u) << 13);
        return new RenderStateKey(packed);
    }

    /// <summary>
    /// Gets the packed face-culling mode.
    /// </summary>
    public RhiCullMode CullMode => (RhiCullMode)(Packed & 0x3u);

    /// <summary>
    /// Gets the packed color-blending mode.
    /// </summary>
    public RhiBlendMode BlendMode => (RhiBlendMode)((Packed >> 2) & 0x7u);

    /// <summary>
    /// Gets the packed depth-testing mode.
    /// </summary>
    public RhiDepthMode DepthMode => (RhiDepthMode)((Packed >> 5) & 0x7u);

    /// <summary>
    /// Gets the packed stencil preset identifier.
    /// </summary>
    public byte StencilPreset => (byte)((Packed >> 8) & 0xFu);

    /// <summary>
    /// Gets a value indicating whether color target writes are enabled.
    /// </summary>
    public bool ColorWriteEnabled => ((Packed >> 12) & 0x1u) != 0u;

    /// <summary>
    /// Gets the packed primitive topology.
    /// </summary>
    public RhiPrimitiveTopology Topology => (RhiPrimitiveTopology)((Packed >> 13) & 0x3u);

    /// <summary>
    /// Resolves the <see cref="StencilPreset"/> into an <see cref="RhiStencilDesc"/>.
    /// </summary>
    public RhiStencilDesc ToStencilDesc() => StencilPreset switch
    {
        StencilPresetTestEqual => new RhiStencilDesc
        {
            Enabled = true,
            ReadMask = 0xFF,
            WriteMask = 0x00,
            Compare = RhiCompareFunc.Equal,
            PassOp = RhiStencilOp.Keep,
            FailOp = RhiStencilOp.Keep,
            DepthFailOp = RhiStencilOp.Keep
        },
        StencilPresetWrite => new RhiStencilDesc
        {
            Enabled = true,
            ReadMask = 0xFF,
            WriteMask = (byte)(_stencilOptions >> 8),
            Compare = RhiCompareFunc.Always,
            PassOp = RhiStencilOp.Replace,
            FailOp = RhiStencilOp.Keep,
            DepthFailOp = RhiStencilOp.Keep
        },
        StencilPresetTest => new RhiStencilDesc
        {
            Enabled = true,
            ReadMask = (byte)_stencilOptions,
            WriteMask = 0,
            Compare = (RhiCompareFunc)((_stencilOptions >> 16) & 7u),
            PassOp = RhiStencilOp.Keep,
            FailOp = RhiStencilOp.Keep,
            DepthFailOp = RhiStencilOp.Keep
        },
        _ => RhiStencilDesc.Disabled
    };

    /// <inheritdoc />
    public bool Equals(RenderStateKey other) => Packed == other.Packed && _stencilOptions == other._stencilOptions;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RenderStateKey other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Packed, _stencilOptions);

    /// <summary>
    /// Compares two render state keys for value equality.
    /// </summary>
    public static bool operator ==(RenderStateKey left, RenderStateKey right) => left.Equals(right);

    /// <summary>
    /// Compares two render state keys for value inequality.
    /// </summary>
    public static bool operator !=(RenderStateKey left, RenderStateKey right) => !left.Equals(right);
}
