using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.Passes;

/// <summary>Twenty-DWORD payload for screen-space reflections.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct SsrRootConstants
{
    /// <summary>HDR color texture bindless index.</summary>
    public uint ColorTextureIndex;
    /// <summary>Linear normal-depth texture bindless index.</summary>
    public uint DepthTextureIndex;
    /// <summary>Reflection blend intensity.</summary>
    public float Intensity;
    /// <summary>Maximum raymarch distance in world units.</summary>
    public float MaxDistance;
    /// <summary>Depth hit thickness threshold in world units.</summary>
    public float Thickness;
    /// <summary>Projection X offset (M31 for perspective, M41 for orthographic).</summary>
    public float ProjectionOffsetX;
    /// <summary>Projection Y offset (M32 for perspective, M42 for orthographic).</summary>
    public float ProjectionOffsetY;
    /// <summary>One for orthographic projection, zero for perspective.</summary>
    public float IsOrthographic;
    /// <summary>View matrix column 0 in xyz, projection M11 in w.</summary>
    public Vector4 ViewCol0ProjX;
    /// <summary>View matrix column 1 in xyz, projection M22 in w.</summary>
    public Vector4 ViewCol1ProjY;
    /// <summary>View matrix column 2 in xyz, camera far plane in w.</summary>
    public Vector4 ViewCol2Far;
}
