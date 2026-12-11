using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Root-constant payload for the half-resolution depth-aware bilateral AO blur pass (8 DWORDs).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct AoBlurRootConstants
{
    /// <summary>Bindless texture index of the raw half-resolution AO buffer.</summary>
    public uint AoRawIdx;

    /// <summary>Relative depth sigma controlling edge preservation.</summary>
    public float DepthSigma;

    /// <summary>Reciprocal half-resolution target dimensions.</summary>
    public Vector2 InvHalfRes;

    /// <summary>Reserved padding.</summary>
    public uint Pad0;

    /// <summary>Reserved padding.</summary>
    public uint Pad1;

    /// <summary>Reserved padding.</summary>
    public uint Pad2;

    /// <summary>Reserved padding.</summary>
    public uint Pad3;
}
