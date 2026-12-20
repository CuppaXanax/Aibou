using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Aibou.Core.Math;

/// <summary>Defines an axis-aligned 3D box by its minimum and maximum corners.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct BoundingBox(Vector3 min, Vector3 max)
{
    /// <summary>The min.</summary>
    public Vector3 Min = min;
    /// <summary>The max.</summary>
    public Vector3 Max = max;

    /// <summary>Gets the center.</summary>
    public readonly Vector3 Center => (Min + Max) * 0.5f;
    /// <summary>Gets the extents.</summary>
    public readonly Vector3 Extents => (Max - Min) * 0.5f;

    /// <summary>Gets the empty.</summary>
    public static BoundingBox Empty => new(
        new Vector3(float.MaxValue),
        new Vector3(float.MinValue));

    /// <summary>Expands this bounding box to include the specified point or bounds.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Encapsulate(Vector3 point)
    {
        Min = Vector3.Min(Min, point);
        Max = Vector3.Max(Max, point);
    }

    /// <summary>Converts this instance to bounding sphere.</summary>
    public readonly BoundingSphere ToBoundingSphere()
    {
        Vector3 center = Center;
        float radius = Vector3.Distance(center, Max);
        return new BoundingSphere(center, radius);
    }
}
