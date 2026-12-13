using System.Runtime.InteropServices;

namespace Aibou.Rendering.Passes;

/// <summary>Eight-DWORD payload for thin-lens HDR bokeh depth of field.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct DepthOfFieldRootConstants
{
    /// <summary>HDR color texture bindless index.</summary>
    public uint ColorTextureIndex;
    /// <summary>Linear normal-depth texture bindless index.</summary>
    public uint DepthTextureIndex;
    /// <summary>Focus plane distance in world units.</summary>
    public float FocusDistance;
    /// <summary>Focal range half-width in world units.</summary>
    public float FocalRange;
    /// <summary>Maximum bokeh disk radius in pixels.</summary>
    public float MaxBlurRadius;
    /// <summary>Reciprocal output width.</summary>
    public float InvWidth;
    /// <summary>Reciprocal output height.</summary>
    public float InvHeight;
    /// <summary>Uniform alignment padding.</summary>
    public float Padding0;
}
