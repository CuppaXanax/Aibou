using System.Numerics;

namespace Aibou.Core.Math;

/// <summary>Defines a capsule as a line segment swept by a sphere of <see cref="Radius"/>.</summary>
public readonly record struct Capsule(Vector3 PointA, Vector3 PointB, float Radius)
{
    private const float LengthSquaredEpsilon = 1e-12f;

    /// <summary>Gets the midpoint of the capsule's central segment.</summary>
    public Vector3 Center => (PointA + PointB) * 0.5f;

    /// <summary>Gets the length of the capsule's central segment.</summary>
    public float SegmentLength => Vector3.Distance(PointA, PointB);

    /// <summary>Determines whether <paramref name="point"/> lies inside or on the capsule.</summary>
    public bool Contains(Vector3 point)
    {
        float radius = MathF.Max(0f, Radius);
        return GeometryMath.DistanceSquaredToSegment(point, PointA, PointB) <= radius * radius;
    }

    /// <summary>Returns the closest point in or on the capsule to <paramref name="point"/>.</summary>
    public Vector3 ClosestPoint(Vector3 point)
    {
        Vector3 axisPoint = GeometryMath.ClosestPointOnSegment(point, PointA, PointB);
        Vector3 offset = point - axisPoint;
        float distanceSquared = offset.LengthSquared();
        float radius = MathF.Max(0f, Radius);
        if (distanceSquared <= radius * radius || distanceSquared <= LengthSquaredEpsilon)
        {
            return point;
        }

        return axisPoint + (offset * (radius / MathF.Sqrt(distanceSquared)));
    }

    /// <summary>Determines whether this capsule intersects <paramref name="sphere"/>.</summary>
    public bool Intersects(in BoundingSphere sphere)
    {
        float combinedRadius = MathF.Max(0f, Radius) + MathF.Max(0f, sphere.Radius);
        return GeometryMath.DistanceSquaredToSegment(sphere.Center, PointA, PointB) <= combinedRadius * combinedRadius;
    }

    /// <summary>Determines whether this capsule intersects <paramref name="other"/>.</summary>
    public bool Intersects(in Capsule other)
    {
        float distance = GeometryMath.ClosestPointsBetweenSegments(
            PointA, PointB, other.PointA, other.PointB, out _, out _);
        float combinedRadius = MathF.Max(0f, Radius) + MathF.Max(0f, other.Radius);
        return distance <= combinedRadius;
    }

    /// <summary>Intersects a forward ray with the capsule and returns its nearest non-negative hit parameter.</summary>
    public bool TryIntersectRay(Vector3 rayOrigin, Vector3 rayDirection, out float distance)
    {
        float directionLengthSquared = rayDirection.LengthSquared();
        if (directionLengthSquared <= LengthSquaredEpsilon || !float.IsFinite(directionLengthSquared))
        {
            distance = 0f;
            return false;
        }

        float radius = MathF.Max(0f, Radius);
        Vector3 segment = PointB - PointA;
        float segmentLengthSquared = segment.LengthSquared();
        if (segmentLengthSquared <= LengthSquaredEpsilon)
        {
            return GeometryMath.TryIntersectRaySphere(rayOrigin, rayDirection, PointA, radius, out distance);
        }

        Vector3 axis = segment / MathF.Sqrt(segmentLengthSquared);
        Vector3 fromA = rayOrigin - PointA;
        Vector3 rayPerpendicular = rayDirection - (axis * Vector3.Dot(rayDirection, axis));
        Vector3 originPerpendicular = fromA - (axis * Vector3.Dot(fromA, axis));
        float a = rayPerpendicular.LengthSquared();
        float b = 2f * Vector3.Dot(rayPerpendicular, originPerpendicular);
        float c = originPerpendicular.LengthSquared() - (radius * radius);
        float best = float.PositiveInfinity;

        if (a > LengthSquaredEpsilon)
        {
            float discriminant = (b * b) - (4f * a * c);
            if (discriminant >= 0f && float.IsFinite(discriminant))
            {
                float root = MathF.Sqrt(discriminant);
                ConsiderCylinder((-b - root) / (2f * a));
                ConsiderCylinder((-b + root) / (2f * a));
            }
        }

        ConsiderHemisphere(PointA, -axis, rayOrigin, rayDirection, radius, ref best);
        ConsiderHemisphere(PointB, axis, rayOrigin, rayDirection, radius, ref best);

        if (!float.IsFinite(best))
        {
            distance = 0f;
            return false;
        }

        distance = best;
        return true;

        void ConsiderCylinder(float t)
        {
            if (t < 0f || !float.IsFinite(t))
            {
                return;
            }

            float axial = Vector3.Dot(fromA + (rayDirection * t), axis);
            if (axial >= 0f && axial <= MathF.Sqrt(segmentLengthSquared))
            {
                best = MathF.Min(best, t);
            }
        }
    }

    private static void ConsiderHemisphere(
        Vector3 center,
        Vector3 hemisphereDirection,
        Vector3 rayOrigin,
        Vector3 rayDirection,
        float radius,
        ref float best)
    {
        Vector3 offset = rayOrigin - center;
        float a = rayDirection.LengthSquared();
        float halfB = Vector3.Dot(offset, rayDirection);
        float c = offset.LengthSquared() - (radius * radius);
        float discriminant = (halfB * halfB) - (a * c);
        if (discriminant < 0f || !float.IsFinite(discriminant))
        {
            return;
        }

        float root = MathF.Sqrt(discriminant);
        ConsiderHemisphereHit((-halfB - root) / a, center, hemisphereDirection, rayOrigin, rayDirection, ref best);
        ConsiderHemisphereHit((-halfB + root) / a, center, hemisphereDirection, rayOrigin, rayDirection, ref best);
    }

    private static void ConsiderHemisphereHit(
        float t,
        Vector3 center,
        Vector3 hemisphereDirection,
        Vector3 rayOrigin,
        Vector3 rayDirection,
        ref float best)
    {
        if (t < 0f || !float.IsFinite(t) || t >= best)
        {
            return;
        }

        Vector3 hit = rayOrigin + (rayDirection * t);
        if (Vector3.Dot(hit - center, hemisphereDirection) >= -1e-6f)
        {
            best = t;
        }
    }
}
