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
    /// Packed 32-bit render state bitfield (<c>cull:2 | blend:3 | depth:3 | stencilPreset:4 | colorWrite:1 | topology:2</c>).
    /// </summary>
    public readonly uint Packed;

    /// <summary>
    /// Initializes a new <see cref="RenderStateKey"/> from a pre-packed bitfield value.
    /// </summary>
    public RenderStateKey(uint packed)
    {
        Packed = packed;
    }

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
        _ => RhiStencilDesc.Disabled
    };

    /// <inheritdoc />
    public bool Equals(RenderStateKey other) => Packed == other.Packed;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RenderStateKey other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Packed);

    /// <summary>
    /// Compares two render state keys for value equality.
    /// </summary>
    public static bool operator ==(RenderStateKey left, RenderStateKey right) => left.Equals(right);

    /// <summary>
    /// Compares two render state keys for value inequality.
    /// </summary>
    public static bool operator !=(RenderStateKey left, RenderStateKey right) => !left.Equals(right);
}
