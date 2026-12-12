using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.Lighting;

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

    /// <summary>Constant buffer alignment padding.</summary>
    public uint Padding0;

    /// <summary>Constant buffer alignment padding.</summary>
    public uint Padding1;

    /// <summary>Constant buffer alignment padding.</summary>
    public uint Padding2;
}
