using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Root-constant payload for the full-resolution indirect lighting composite and debug visualization pass (12 DWORDs).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct CompositeRootConstants
{
    /// <summary>Bindless texture index of the full-resolution indirect lighting buffer.</summary>
    public uint IndirectIdx;

    /// <summary>Bindless texture index of the half-resolution filtered AO buffer.</summary>
    public uint AoFinalIdx;

    /// <summary>Bindless texture index of the full-resolution NormalDepth buffer.</summary>
    public uint NormalDepthIdx;

    /// <summary>Active <see cref="Aibou.Rendering.Lighting.LightingDebugView"/> mode cast to <see cref="uint"/>.</summary>
    public uint DebugView;

    /// <summary>Reciprocal full-resolution target dimensions.</summary>
    public Vector2 InvFullRes;

    /// <summary>Reciprocal half-resolution AO dimensions.</summary>
    public Vector2 InvHalfRes;

    /// <summary>Composite flags (bit 0 = AO enabled).</summary>
    public uint Flags;

    /// <summary>AO power/intensity exponent.</summary>
    public float AoIntensity;

    /// <summary>Reserved padding.</summary>
    public uint Pad1;

    /// <summary>Reserved padding.</summary>
    public uint Pad2;
}
