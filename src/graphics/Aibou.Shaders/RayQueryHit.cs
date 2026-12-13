using System.Runtime.InteropServices;

namespace Aibou.Shaders;

/// <summary>
/// Holds the committed triangle intersection result returned by <see cref="ShaderMath.TraceClosestHitRay"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct RayQueryHit
{
    /// <summary>Whether the ray intersected a triangle.</summary>
    public bool Hit;

    /// <summary>The parametric ray distance to the committed intersection point.</summary>
    public float Distance;

    /// <summary>The user-defined instance identifier of the intersected geometry.</summary>
    public uint InstanceId;

    /// <summary>The zero-based triangle primitive index within the intersected geometry.</summary>
    public uint PrimitiveIndex;

    /// <summary>The triangle barycentric coordinates at the intersection point.</summary>
    public Float2 Barycentrics;
}
