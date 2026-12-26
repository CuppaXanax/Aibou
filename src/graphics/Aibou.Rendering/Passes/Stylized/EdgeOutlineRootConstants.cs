using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.Passes;

/// <summary>CPU layout of the screen-space outline shader root constants.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct EdgeOutlineRootConstants
{
    /// <summary>The ink color and blend strength.</summary>
    public Vector4 InkAndStrength;

    /// <summary>Normal and depth thresholds, then inverse viewport dimensions.</summary>
    public Vector4 Parameters;

    /// <summary>The bindless normal-depth texture index.</summary>
    public uint TextureIndex;

    /// <summary>Whether the normal length carries reflection roughness.</summary>
    public uint PackedRoughness;

    /// <summary>Root constant alignment.</summary>
    public uint Padding1;

    /// <summary>Root constant alignment.</summary>
    public uint Padding2;

    /// <summary>Fog start and end depths.</summary>
    public Vector4 FogParams;

    /// <summary>Fog target color.</summary>
    public Vector4 FogColor;
}
