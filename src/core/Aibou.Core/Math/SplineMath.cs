using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aibou.Core.Math;

/// <summary>
/// Provides parametric curve evaluation for cubic Bézier, Hermite, and Catmull-Rom splines over scalars and <see cref="Vector3"/>.
/// </summary>
public static class SplineMath
{
    /// <summary>Evaluates a scalar cubic Bézier curve at parameter <paramref name="t"/> in <c>[0, 1]</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float CubicBezier(float p0, float p1, float p2, float p3, float t)
    {
        float u = 1f - t;
        float uu = u * u;
        float tt = t * t;
        return (uu * u * p0) + (3f * uu * t * p1) + (3f * u * tt * p2) + (tt * t * p3);
    }

    /// <summary>Evaluates a 3D cubic Bézier curve at parameter <paramref name="t"/> in <c>[0, 1]</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 CubicBezier(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float u = 1f - t;
        float uu = u * u;
        float tt = t * t;
        return (p0 * (uu * u)) + (p1 * (3f * uu * t)) + (p2 * (3f * u * tt)) + (p3 * (tt * t));
    }

    /// <summary>Evaluates the first derivative (tangent) of a scalar cubic Bézier curve at parameter <paramref name="t"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float CubicBezierTangent(float p0, float p1, float p2, float p3, float t)
    {
        float u = 1f - t;
        return (3f * u * u * (p1 - p0)) + (6f * u * t * (p2 - p1)) + (3f * t * t * (p3 - p2));
    }

    /// <summary>Evaluates the first derivative (tangent) of a 3D cubic Bézier curve at parameter <paramref name="t"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 CubicBezierTangent(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float u = 1f - t;
        return ((p1 - p0) * (3f * u * u)) + ((p2 - p1) * (6f * u * t)) + ((p3 - p2) * (3f * t * t));
    }

    /// <summary>Evaluates a scalar cubic Hermite spline between <paramref name="p0"/> and <paramref name="p1"/> with tangents <paramref name="m0"/> and <paramref name="m1"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Hermite(float p0, float m0, float p1, float m1, float t)
    {
        float tt = t * t;
        float ttt = tt * t;
        float h00 = (2f * ttt) - (3f * tt) + 1f;
        float h10 = ttt - (2f * tt) + t;
        float h01 = (-2f * ttt) + (3f * tt);
        float h11 = ttt - tt;
        return (h00 * p0) + (h10 * m0) + (h01 * p1) + (h11 * m1);
    }

    /// <summary>Evaluates a 3D cubic Hermite spline between <paramref name="p0"/> and <paramref name="p1"/> with tangents <paramref name="m0"/> and <paramref name="m1"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 Hermite(Vector3 p0, Vector3 m0, Vector3 p1, Vector3 m1, float t)
    {
        float tt = t * t;
        float ttt = tt * t;
        float h00 = (2f * ttt) - (3f * tt) + 1f;
        float h10 = ttt - (2f * tt) + t;
        float h01 = (-2f * ttt) + (3f * tt);
        float h11 = ttt - tt;
        return (p0 * h00) + (m0 * h10) + (p1 * h01) + (m1 * h11);
    }

    /// <summary>Evaluates a uniform scalar Catmull-Rom spline segment between <paramref name="p1"/> and <paramref name="p2"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float CatmullRom(float p0, float p1, float p2, float p3, float t)
    {
        float tt = t * t;
        float ttt = tt * t;
        return 0.5f * (
            (2f * p1) +
            ((-p0 + p2) * t) +
            (((2f * p0) - (5f * p1) + (4f * p2) - p3) * tt) +
            ((-p0 + (3f * p1) - (3f * p2) + p3) * ttt));
    }

    /// <summary>Evaluates a uniform 3D Catmull-Rom spline segment between <paramref name="p1"/> and <paramref name="p2"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float tt = t * t;
        float ttt = tt * t;
        return 0.5f * (
            (2f * p1) +
            ((-p0 + p2) * t) +
            (((2f * p0) - (5f * p1) + (4f * p2) - p3) * tt) +
            ((-p0 + (3f * p1) - (3f * p2) + p3) * ttt));
    }
}
