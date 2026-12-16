using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aibou.Core.Math;

/// <summary>
/// Provides gameplay extensions over <see cref="Vector2"/> and <see cref="Vector3"/> using right-handed Y-up
/// (<c>-Z</c> forward, <c>+X</c> right) and canonical radian conventions.
/// </summary>
public static class VectorMathExtensions
{
    private const float LengthSquaredEpsilon = 1e-12f;

    /// <summary>Normalizes <paramref name="value"/> safely, returning <paramref name="fallback"/> if degenerate or non-finite.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 NormalizeSafe(this Vector3 value, Vector3 fallback = default)
    {
        float lenSq = value.LengthSquared();
        if (lenSq <= LengthSquaredEpsilon || !float.IsFinite(lenSq))
        {
            return fallback;
        }

        return value / MathF.Sqrt(lenSq);
    }

    /// <summary>Attempts to normalize <paramref name="value"/>; returns <see langword="false"/> if degenerate or non-finite.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryNormalize(this Vector3 value, out Vector3 normalized)
    {
        float lenSq = value.LengthSquared();
        if (lenSq <= LengthSquaredEpsilon || !float.IsFinite(lenSq))
        {
            normalized = Vector3.Zero;
            return false;
        }

        normalized = value / MathF.Sqrt(lenSq);
        return true;
    }

    /// <summary>Returns <see langword="true"/> if every component of <paramref name="value"/> is within <paramref name="epsilon"/> of zero.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNearlyZero(this Vector3 value, float epsilon = Mathf.DefaultEpsilon) =>
        MathF.Abs(value.X) <= epsilon &&
        MathF.Abs(value.Y) <= epsilon &&
        MathF.Abs(value.Z) <= epsilon;

    /// <summary>Returns <see langword="true"/> if every component of <paramref name="a"/> and <paramref name="b"/> differs by at most <paramref name="epsilon"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool NearlyEquals(this Vector3 a, Vector3 b, float epsilon = Mathf.DefaultEpsilon) =>
        (a - b).IsNearlyZero(epsilon);

    /// <summary>Clamps the Euclidean length of <paramref name="value"/> to at most <paramref name="maxLength"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 ClampMagnitude(this Vector3 value, float maxLength)
    {
        if (maxLength <= 0f)
        {
            return Vector3.Zero;
        }

        float lenSq = value.LengthSquared();
        if (lenSq > maxLength * maxLength)
        {
            return value * (maxLength / MathF.Sqrt(lenSq));
        }

        return value;
    }

    /// <summary>Moves <paramref name="current"/> toward <paramref name="target"/> by at most <paramref name="maxDistanceDelta"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 MoveTowards(this Vector3 current, Vector3 target, float maxDistanceDelta)
    {
        if (maxDistanceDelta <= 0f)
        {
            return current;
        }

        Vector3 diff = target - current;
        float distSq = diff.LengthSquared();
        if (distSq == 0f || distSq <= maxDistanceDelta * maxDistanceDelta)
        {
            return target;
        }

        return current + (diff * (maxDistanceDelta / MathF.Sqrt(distSq)));
    }

    /// <summary>
    /// Gradually moves <paramref name="current"/> toward <paramref name="target"/> using a critically damped spring
    /// with explicit <paramref name="currentVelocity"/>, <paramref name="smoothTime"/>, <paramref name="maxSpeed"/>, and <paramref name="deltaTime"/>.
    /// </summary>
    public static Vector3 SmoothDamp(
        this Vector3 current,
        Vector3 target,
        ref Vector3 currentVelocity,
        float smoothTime,
        float maxSpeed,
        float deltaTime)
    {
        if (deltaTime <= 0f || !float.IsFinite(deltaTime))
        {
            return current;
        }

        smoothTime = MathF.Max(0.0001f, smoothTime);
        float omega = 2f / smoothTime;
        float x = omega * deltaTime;
        float exp = 1f / (1f + x + (0.48f * x * x) + (0.235f * x * x * x));

        Vector3 change = current - target;
        Vector3 originalTarget = target;

        float maxChange = maxSpeed * smoothTime;
        if (float.IsFinite(maxChange) && maxChange >= 0f)
        {
            change = change.ClampMagnitude(maxChange);
        }

        target = current - change;
        Vector3 temp = (currentVelocity + (omega * change)) * deltaTime;
        currentVelocity = (currentVelocity - (omega * temp)) * exp;
        Vector3 output = target + ((change + temp) * exp);

        Vector3 origMinusCurrent = originalTarget - current;
        Vector3 outMinusOrig = output - originalTarget;
        if (Vector3.Dot(origMinusCurrent, outMinusOrig) > 0f)
        {
            output = originalTarget;
            currentVelocity = (output - originalTarget) / deltaTime;
        }

        return output;
    }

    /// <summary>Projects <paramref name="vector"/> onto <paramref name="onNormal"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 Project(this Vector3 vector, Vector3 onNormal)
    {
        float denom = onNormal.LengthSquared();
        if (denom <= LengthSquaredEpsilon || !float.IsFinite(denom))
        {
            return Vector3.Zero;
        }

        return onNormal * (Vector3.Dot(vector, onNormal) / denom);
    }

    /// <summary>Projects <paramref name="vector"/> onto the plane defined by <paramref name="planeNormal"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 ProjectOnPlane(this Vector3 vector, Vector3 planeNormal) =>
        vector - vector.Project(planeNormal);

    /// <summary>Returns the unsigned angle in radians in <c>[0, π]</c> between <paramref name="from"/> and <paramref name="to"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float AngleRadians(this Vector3 from, Vector3 to)
    {
        float denom = MathF.Sqrt(from.LengthSquared() * to.LengthSquared());
        if (denom <= LengthSquaredEpsilon || !float.IsFinite(denom))
        {
            return 0f;
        }

        float dot = System.Math.Clamp(Vector3.Dot(from, to) / denom, -1f, 1f);
        return MathF.Acos(dot);
    }

    /// <summary>Returns the signed angle in radians in <c>[-π, π]</c> from <paramref name="from"/> to <paramref name="to"/> around <paramref name="axis"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float SignedAngleRadians(this Vector3 from, Vector3 to, Vector3 axis)
    {
        float unsignedAngle = from.AngleRadians(to);
        Vector3 cross = Vector3.Cross(from, to);
        float sign = Vector3.Dot(axis, cross) < 0f ? -1f : 1f;
        return unsignedAngle * sign;
    }

    /// <summary>
    /// Rotates <paramref name="current"/> toward <paramref name="target"/> by at most <paramref name="maxRadiansDelta"/> radians
    /// and adjusts its magnitude by at most <paramref name="maxMagnitudeDelta"/>.
    /// </summary>
    public static Vector3 RotateTowards(
        this Vector3 current,
        Vector3 target,
        float maxRadiansDelta,
        float maxMagnitudeDelta)
    {
        float currentLen = current.Length();
        float targetLen = target.Length();

        if (currentLen <= 1e-6f || targetLen <= 1e-6f)
        {
            return current.MoveTowards(target, MathF.Max(0f, maxMagnitudeDelta));
        }

        Vector3 currentDir = current / currentLen;
        Vector3 targetDir = target / targetLen;

        float angle = currentDir.AngleRadians(targetDir);
        Vector3 newDir;
        if (angle <= 1e-6f || maxRadiansDelta >= angle)
        {
            newDir = targetDir;
        }
        else if (maxRadiansDelta <= 0f)
        {
            newDir = currentDir;
        }
        else
        {
            Quaternion fullRot = QuaternionMathExtensions.FromToRotation(currentDir, targetDir);
            Quaternion stepRot = Quaternion.Slerp(Quaternion.Identity, fullRot, maxRadiansDelta / angle);
            newDir = Vector3.Transform(currentDir, stepRot).NormalizeSafe(targetDir);
        }

        float newLen = Mathf.MoveTowards(currentLen, targetLen, MathF.Max(0f, maxMagnitudeDelta));
        return newDir * newLen;
    }

    /// <summary>
    /// Spherically interpolates direction and linearly interpolates magnitude between <paramref name="a"/> and <paramref name="b"/>
    /// for <paramref name="t"/> clamped to <c>[0, 1]</c>.
    /// </summary>
    public static Vector3 Slerp(this Vector3 a, Vector3 b, float t)
    {
        t = System.Math.Clamp(t, 0f, 1f);
        float lenA = a.Length();
        float lenB = b.Length();
        if (lenA <= 1e-6f || lenB <= 1e-6f)
        {
            return Vector3.Lerp(a, b, t);
        }

        Vector3 dirA = a / lenA;
        Vector3 dirB = b / lenB;
        float dot = System.Math.Clamp(Vector3.Dot(dirA, dirB), -1f, 1f);

        Vector3 dir;
        if (dot >= 1f - 1e-6f)
        {
            dir = Vector3.Lerp(dirA, dirB, t).NormalizeSafe(dirA);
        }
        else if (dot <= -1f + 1e-6f)
        {
            Quaternion rot = QuaternionMathExtensions.FromToRotation(dirA, dirB);
            dir = Vector3.Transform(dirA, Quaternion.Slerp(Quaternion.Identity, rot, t)).NormalizeSafe(dirB);
        }
        else
        {
            float theta = MathF.Acos(dot);
            float sinTheta = MathF.Sin(theta);
            float wA = MathF.Sin((1f - t) * theta) / sinTheta;
            float wB = MathF.Sin(t * theta) / sinTheta;
            dir = (dirA * wA) + (dirB * wB);
        }

        float len = lenA + ((lenB - lenA) * t);
        return dir * len;
    }

    /// <summary>Normalizes <paramref name="normal"/> and makes <paramref name="tangent"/> unit-length and orthogonal to <paramref name="normal"/>.</summary>
    public static void OrthoNormalize(ref Vector3 normal, ref Vector3 tangent)
    {
        normal = normal.NormalizeSafe(Vector3.UnitY);
        Vector3 projected = tangent - (normal * Vector3.Dot(tangent, normal));
        if (!projected.TryNormalize(out tangent))
        {
            GeometryMath.BuildOrthonormalBasis(normal, out tangent, out _);
        }
    }

    /// <summary>Builds two mutually orthogonal unit vectors (<paramref name="axis1"/>, <paramref name="axis2"/>) perpendicular to <paramref name="normal"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void FindBestAxisVectors(this Vector3 normal, out Vector3 axis1, out Vector3 axis2) =>
        GeometryMath.BuildOrthonormalBasis(normal, out axis1, out axis2);

    /// <summary>Mirrors <paramref name="value"/> across the plane passing through the origin with normal <paramref name="planeNormal"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 MirrorByPlane(this Vector3 value, Vector3 planeNormal)
    {
        if (!planeNormal.TryNormalize(out Vector3 n))
        {
            return value;
        }

        return value - (2f * Vector3.Dot(value, n) * n);
    }

    /// <summary>Returns the squared horizontal distance between <paramref name="a"/> and <paramref name="b"/> on the XZ plane.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float DistanceSquaredXZ(this Vector3 a, Vector3 b)
    {
        float dx = a.X - b.X;
        float dz = a.Z - b.Z;
        return (dx * dx) + (dz * dz);
    }

    /// <summary>Projects <paramref name="value"/> onto the XZ plane (<c>Y = 0</c>) and normalizes it safely.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 NormalizeXZ(this Vector3 value, Vector3 fallback = default) =>
        new Vector3(value.X, 0f, value.Z).NormalizeSafe(fallback);

    /// <summary>
    /// Computes the yaw heading angle in radians in <c>(-π, π]</c> around <c>+Y</c> for right-handed Y-up
    /// coordinates where forward is <c>-Z</c> (<c>0</c> rad) and left (<c>-X</c>) is <c>+π/2</c>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float HeadingRadians(this Vector3 direction)
    {
        if (MathF.Abs(direction.X) <= 1e-12f && MathF.Abs(direction.Z) <= 1e-12f)
        {
            return 0f;
        }

        return MathF.Atan2(-direction.X, -direction.Z);
    }

    /// <summary>Snaps each component of <paramref name="value"/> to the nearest multiple of <paramref name="gridSize"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 SnapToGrid(this Vector3 value, float gridSize)
    {
        if (gridSize <= 0f || !float.IsFinite(gridSize))
        {
            return value;
        }

        return new Vector3(
            MathF.Round(value.X / gridSize) * gridSize,
            MathF.Round(value.Y / gridSize) * gridSize,
            MathF.Round(value.Z / gridSize) * gridSize);
    }

    /// <summary>Normalizes <paramref name="value"/> safely, returning <paramref name="fallback"/> if degenerate or non-finite.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector2 NormalizeSafe(this Vector2 value, Vector2 fallback = default)
    {
        float lenSq = value.LengthSquared();
        if (lenSq <= LengthSquaredEpsilon || !float.IsFinite(lenSq))
        {
            return fallback;
        }

        return value / MathF.Sqrt(lenSq);
    }

    /// <summary>Attempts to normalize <paramref name="value"/>; returns <see langword="false"/> if degenerate or non-finite.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryNormalize(this Vector2 value, out Vector2 normalized)
    {
        float lenSq = value.LengthSquared();
        if (lenSq <= LengthSquaredEpsilon || !float.IsFinite(lenSq))
        {
            normalized = Vector2.Zero;
            return false;
        }

        normalized = value / MathF.Sqrt(lenSq);
        return true;
    }

    /// <summary>Returns <see langword="true"/> if both components of <paramref name="value"/> are within <paramref name="epsilon"/> of zero.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNearlyZero(this Vector2 value, float epsilon = Mathf.DefaultEpsilon) =>
        MathF.Abs(value.X) <= epsilon &&
        MathF.Abs(value.Y) <= epsilon;

    /// <summary>Returns <see langword="true"/> if both components of <paramref name="a"/> and <paramref name="b"/> differ by at most <paramref name="epsilon"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool NearlyEquals(this Vector2 a, Vector2 b, float epsilon = Mathf.DefaultEpsilon) =>
        (a - b).IsNearlyZero(epsilon);

    /// <summary>Clamps the Euclidean length of <paramref name="value"/> to at most <paramref name="maxLength"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector2 ClampMagnitude(this Vector2 value, float maxLength)
    {
        if (maxLength <= 0f)
        {
            return Vector2.Zero;
        }

        float lenSq = value.LengthSquared();
        if (lenSq > maxLength * maxLength)
        {
            return value * (maxLength / MathF.Sqrt(lenSq));
        }

        return value;
    }

    /// <summary>Moves <paramref name="current"/> toward <paramref name="target"/> by at most <paramref name="maxDistanceDelta"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector2 MoveTowards(this Vector2 current, Vector2 target, float maxDistanceDelta)
    {
        if (maxDistanceDelta <= 0f)
        {
            return current;
        }

        Vector2 diff = target - current;
        float distSq = diff.LengthSquared();
        if (distSq == 0f || distSq <= maxDistanceDelta * maxDistanceDelta)
        {
            return target;
        }

        return current + (diff * (maxDistanceDelta / MathF.Sqrt(distSq)));
    }

    /// <summary>
    /// Gradually moves <paramref name="current"/> toward <paramref name="target"/> using a critically damped spring
    /// with explicit <paramref name="currentVelocity"/>, <paramref name="smoothTime"/>, <paramref name="maxSpeed"/>, and <paramref name="deltaTime"/>.
    /// </summary>
    public static Vector2 SmoothDamp(
        this Vector2 current,
        Vector2 target,
        ref Vector2 currentVelocity,
        float smoothTime,
        float maxSpeed,
        float deltaTime)
    {
        if (deltaTime <= 0f || !float.IsFinite(deltaTime))
        {
            return current;
        }

        smoothTime = MathF.Max(0.0001f, smoothTime);
        float omega = 2f / smoothTime;
        float x = omega * deltaTime;
        float exp = 1f / (1f + x + (0.48f * x * x) + (0.235f * x * x * x));

        Vector2 change = current - target;
        Vector2 originalTarget = target;

        float maxChange = maxSpeed * smoothTime;
        if (float.IsFinite(maxChange) && maxChange >= 0f)
        {
            change = change.ClampMagnitude(maxChange);
        }

        target = current - change;
        Vector2 temp = (currentVelocity + (omega * change)) * deltaTime;
        currentVelocity = (currentVelocity - (omega * temp)) * exp;
        Vector2 output = target + ((change + temp) * exp);

        Vector2 origMinusCurrent = originalTarget - current;
        Vector2 outMinusOrig = output - originalTarget;
        if (Vector2.Dot(origMinusCurrent, outMinusOrig) > 0f)
        {
            output = originalTarget;
            currentVelocity = (output - originalTarget) / deltaTime;
        }

        return output;
    }

    /// <summary>Returns the counter-clockwise perpendicular vector <c>(-Y, X)</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector2 Perpendicular(this Vector2 value) =>
        new(-value.Y, value.X);

    /// <summary>Returns the unsigned angle in radians in <c>[0, π]</c> between <paramref name="from"/> and <paramref name="to"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float AngleRadians(this Vector2 from, Vector2 to)
    {
        float denom = MathF.Sqrt(from.LengthSquared() * to.LengthSquared());
        if (denom <= LengthSquaredEpsilon || !float.IsFinite(denom))
        {
            return 0f;
        }

        float dot = System.Math.Clamp(Vector2.Dot(from, to) / denom, -1f, 1f);
        return MathF.Acos(dot);
    }

    /// <summary>Returns the signed counter-clockwise angle in radians in <c>(-π, π]</c> from <paramref name="from"/> to <paramref name="to"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float SignedAngleRadians(this Vector2 from, Vector2 to)
    {
        if (from.LengthSquared() <= LengthSquaredEpsilon || to.LengthSquared() <= LengthSquaredEpsilon)
        {
            return 0f;
        }

        float cross = (from.X * to.Y) - (from.Y * to.X);
        float dot = Vector2.Dot(from, to);
        return MathF.Atan2(cross, dot);
    }

    /// <summary>Rotates <paramref name="value"/> counter-clockwise by <paramref name="radians"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector2 Rotate(this Vector2 value, float radians)
    {
        (float sin, float cos) = MathF.SinCos(radians);
        return new Vector2(
            (value.X * cos) - (value.Y * sin),
            (value.X * sin) + (value.Y * cos));
    }

    /// <summary>Snaps each component of <paramref name="value"/> to the nearest multiple of <paramref name="gridSize"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector2 SnapToGrid(this Vector2 value, float gridSize)
    {
        if (gridSize <= 0f || !float.IsFinite(gridSize))
        {
            return value;
        }

        return new Vector2(
            MathF.Round(value.X / gridSize) * gridSize,
            MathF.Round(value.Y / gridSize) * gridSize);
    }
}
