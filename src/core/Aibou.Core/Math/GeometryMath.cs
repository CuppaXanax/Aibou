using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aibou.Core.Math;

/// <summary>
/// Provides 3D computational geometry helpers including barycentric coordinates, segment distance,
/// ray-primitive intersections, and branchless orthonormal basis construction.
/// </summary>
public static class GeometryMath
{
    private const float LengthSquaredEpsilon = 1e-12f;

    /// <summary>
    /// Computes the barycentric coordinates <c>(u, v, w)</c> of point <paramref name="p"/> with respect to
    /// triangle <c>(a, b, c)</c> such that <c>u + v + w = 1</c> and <c>p ≈ u*a + v*b + w*c</c>.
    /// </summary>
    public static Vector3 BarycentricCoordinates(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 v0 = b - a;
        Vector3 v1 = c - a;
        Vector3 v2 = p - a;

        float d00 = Vector3.Dot(v0, v0);
        float d01 = Vector3.Dot(v0, v1);
        float d11 = Vector3.Dot(v1, v1);
        float d20 = Vector3.Dot(v2, v0);
        float d21 = Vector3.Dot(v2, v1);

        float denom = (d00 * d11) - (d01 * d01);
        if (MathF.Abs(denom) <= LengthSquaredEpsilon || !float.IsFinite(denom))
        {
            return new Vector3(1f, 0f, 0f);
        }

        float invDenom = 1f / denom;
        float v = ((d11 * d20) - (d01 * d21)) * invDenom;
        float w = ((d00 * d21) - (d01 * d20)) * invDenom;
        float u = 1f - v - w;
        return new Vector3(u, v, w);
    }

    /// <summary>Returns the closest point on line segment <c>[a, b]</c> to point <paramref name="p"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 ClosestPointOnSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float lenSq = ab.LengthSquared();
        if (lenSq <= LengthSquaredEpsilon || !float.IsFinite(lenSq))
        {
            return a;
        }

        float t = System.Math.Clamp(Vector3.Dot(p - a, ab) / lenSq, 0f, 1f);
        return a + (ab * t);
    }

    /// <summary>Returns the squared Euclidean distance from point <paramref name="p"/> to line segment <c>[a, b]</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float DistanceSquaredToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 closest = ClosestPointOnSegment(p, a, b);
        return Vector3.DistanceSquared(p, closest);
    }

    /// <summary>
    /// Finds the closest points on segments <c>[p1, q1]</c> and <c>[p2, q2]</c>, and returns their distance.
    /// </summary>
    public static float ClosestPointsBetweenSegments(
        Vector3 p1,
        Vector3 q1,
        Vector3 p2,
        Vector3 q2,
        out Vector3 closest1,
        out Vector3 closest2)
    {
        Vector3 d1 = q1 - p1;
        Vector3 d2 = q2 - p2;
        Vector3 r = p1 - p2;
        float a = Vector3.Dot(d1, d1);
        float e = Vector3.Dot(d2, d2);
        float f = Vector3.Dot(d2, r);
        float s;
        float t;

        if (a <= LengthSquaredEpsilon && e <= LengthSquaredEpsilon)
        {
            closest1 = p1;
            closest2 = p2;
            return Vector3.Distance(closest1, closest2);
        }

        if (a <= LengthSquaredEpsilon)
        {
            s = 0f;
            t = System.Math.Clamp(f / e, 0f, 1f);
        }
        else
        {
            float c = Vector3.Dot(d1, r);
            if (e <= LengthSquaredEpsilon)
            {
                t = 0f;
                s = System.Math.Clamp(-c / a, 0f, 1f);
            }
            else
            {
                float b = Vector3.Dot(d1, d2);
                float denominator = (a * e) - (b * b);
                s = denominator > (1e-6f * a * e)
                    ? System.Math.Clamp(((b * f) - (c * e)) / denominator, 0f, 1f)
                    : 0f;
                t = ((b * s) + f) / e;

                if (t < 0f)
                {
                    t = 0f;
                    s = System.Math.Clamp(-c / a, 0f, 1f);
                }
                else if (t > 1f)
                {
                    t = 1f;
                    s = System.Math.Clamp((b - c) / a, 0f, 1f);
                }
            }
        }

        closest1 = p1 + (d1 * s);
        closest2 = p2 + (d2 * t);
        return Vector3.Distance(closest1, closest2);
    }

    /// <summary>
    /// Intersects a ray with an infinite plane defined by <paramref name="planePoint"/> and <paramref name="planeNormal"/>.
    /// Returns <see langword="true"/> when a forward intersection (<c>distance &gt;= 0</c>) exists.
    /// </summary>
    public static bool TryIntersectRayPlane(
        Vector3 rayOrigin,
        Vector3 rayDirection,
        Vector3 planePoint,
        Vector3 planeNormal,
        out float distance)
    {
        float denom = Vector3.Dot(rayDirection, planeNormal);
        if (MathF.Abs(denom) <= 1e-6f || !float.IsFinite(denom))
        {
            distance = 0f;
            return false;
        }

        float t = Vector3.Dot(planePoint - rayOrigin, planeNormal) / denom;
        if (t < 0f || !float.IsFinite(t))
        {
            distance = 0f;
            return false;
        }

        distance = t;
        return true;
    }

    /// <summary>
    /// Intersects a ray with a sphere defined by <paramref name="sphereCenter"/> and <paramref name="sphereRadius"/>.
    /// Returns <see langword="true"/> when a forward intersection (<c>distance &gt;= 0</c>) exists.
    /// </summary>
    public static bool TryIntersectRaySphere(
        Vector3 rayOrigin,
        Vector3 rayDirection,
        Vector3 sphereCenter,
        float sphereRadius,
        out float distance)
    {
        if (sphereRadius < 0f || !float.IsFinite(sphereRadius))
        {
            distance = 0f;
            return false;
        }

        float a = Vector3.Dot(rayDirection, rayDirection);
        if (a <= LengthSquaredEpsilon || !float.IsFinite(a))
        {
            distance = 0f;
            return false;
        }

        Vector3 oc = rayOrigin - sphereCenter;
        float halfB = Vector3.Dot(oc, rayDirection);
        float c = Vector3.Dot(oc, oc) - (sphereRadius * sphereRadius);
        float discriminant = (halfB * halfB) - (a * c);
        if (discriminant < 0f || !float.IsFinite(discriminant))
        {
            distance = 0f;
            return false;
        }

        float sqrtD = MathF.Sqrt(discriminant);
        float t = (-halfB - sqrtD) / a;
        if (t < 0f)
        {
            t = (-halfB + sqrtD) / a;
            if (t < 0f)
            {
                distance = 0f;
                return false;
            }
        }

        distance = t;
        return true;
    }

    /// <summary>
    /// Intersects a ray with an axis-aligned <see cref="BoundingBox"/> using the slab method,
    /// outputting the entry parameter <paramref name="tMin"/> and exit parameter <paramref name="tMax"/>.
    /// </summary>
    public static bool TryIntersectRayBox(
        Vector3 origin,
        Vector3 direction,
        in BoundingBox box,
        out float tMin,
        out float tMax)
    {
        float min = 0f;
        float max = float.PositiveInfinity;

        if (!UpdateSlab(origin.X, direction.X, box.Min.X, box.Max.X, ref min, ref max) ||
            !UpdateSlab(origin.Y, direction.Y, box.Min.Y, box.Max.Y, ref min, ref max) ||
            !UpdateSlab(origin.Z, direction.Z, box.Min.Z, box.Max.Z, ref min, ref max))
        {
            tMin = 0f;
            tMax = 0f;
            return false;
        }

        tMin = min;
        tMax = max;
        return true;
    }

    /// <summary>
    /// Intersects a ray with a triangle <c>(v0, v1, v2)</c> using the Möller–Trumbore algorithm.
    /// Outputs the ray hit parameter <paramref name="distance"/> and triangle barycentric <paramref name="barycentricUv"/>.
    /// </summary>
    public static bool TryIntersectRayTriangle(
        Vector3 rayOrigin,
        Vector3 rayDirection,
        Vector3 v0,
        Vector3 v1,
        Vector3 v2,
        out float distance,
        out Vector2 barycentricUv)
    {
        Vector3 edge1 = v1 - v0;
        Vector3 edge2 = v2 - v0;
        Vector3 h = Vector3.Cross(rayDirection, edge2);
        float det = Vector3.Dot(edge1, h);

        if (MathF.Abs(det) <= 1e-7f || !float.IsFinite(det))
        {
            distance = 0f;
            barycentricUv = Vector2.Zero;
            return false;
        }

        float invDet = 1f / det;
        Vector3 s = rayOrigin - v0;
        float u = invDet * Vector3.Dot(s, h);
        if (u < 0f || u > 1f)
        {
            distance = 0f;
            barycentricUv = Vector2.Zero;
            return false;
        }

        Vector3 q = Vector3.Cross(s, edge1);
        float v = invDet * Vector3.Dot(rayDirection, q);
        if (v < 0f || (u + v) > 1f)
        {
            distance = 0f;
            barycentricUv = Vector2.Zero;
            return false;
        }

        float t = invDet * Vector3.Dot(edge2, q);
        if (t < 0f || !float.IsFinite(t))
        {
            distance = 0f;
            barycentricUv = Vector2.Zero;
            return false;
        }

        distance = t;
        barycentricUv = new Vector2(u, v);
        return true;
    }

    /// <summary>
    /// Constructs a right-handed orthonormal basis (<paramref name="tangent"/>, <paramref name="bitangent"/>)
    /// perpendicular to <paramref name="normal"/> using Duff et al.'s branchless formulation.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void BuildOrthonormalBasis(Vector3 normal, out Vector3 tangent, out Vector3 bitangent)
    {
        Vector3 n = normal.NormalizeSafe(Vector3.UnitY);
        float sign = MathF.CopySign(1f, n.Z);
        float a = -1f / (sign + n.Z);
        float b = n.X * n.Y * a;
        tangent = new Vector3(1f + (sign * n.X * n.X * a), sign * b, -sign * n.X);
        bitangent = new Vector3(b, sign + (n.Y * n.Y * a), -n.Y);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool UpdateSlab(
        float originAxis,
        float dirAxis,
        float boxMinAxis,
        float boxMaxAxis,
        ref float min,
        ref float max)
    {
        if (MathF.Abs(dirAxis) <= LengthSquaredEpsilon)
        {
            return originAxis >= boxMinAxis && originAxis <= boxMaxAxis;
        }

        float invDir = 1f / dirAxis;
        float t1 = (boxMinAxis - originAxis) * invDir;
        float t2 = (boxMaxAxis - originAxis) * invDir;
        if (t1 > t2)
        {
            (t1, t2) = (t2, t1);
        }

        min = MathF.Max(min, t1);
        max = MathF.Min(max, t2);
        return min <= max;
    }
}
