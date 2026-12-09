using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Aibou.Core.Math;

[StructLayout(LayoutKind.Sequential)]
public struct BoundingBox(Vector3 min, Vector3 max)
{
    public Vector3 Min = min;
    public Vector3 Max = max;

    public readonly Vector3 Center => (Min + Max) * 0.5f;
    public readonly Vector3 Extents => (Max - Min) * 0.5f;

    public static BoundingBox Empty => new(
        new Vector3(float.MaxValue),
        new Vector3(float.MinValue));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Encapsulate(Vector3 point)
    {
        Min = Vector3.Min(Min, point);
        Max = Vector3.Max(Max, point);
    }

    public readonly BoundingSphere ToBoundingSphere()
    {
        Vector3 center = Center;
        float radius = Vector3.Distance(center, Max);
        return new BoundingSphere(center, radius);
    }
}
