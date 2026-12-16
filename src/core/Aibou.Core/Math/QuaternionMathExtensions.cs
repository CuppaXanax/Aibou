using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aibou.Core.Math;

/// <summary>
/// Provides gameplay <see cref="Quaternion"/> extensions using right-handed Y-up (<c>-Z</c> forward, <c>+X</c> right)
/// and canonical radian angle conventions.
/// </summary>
public static class QuaternionMathExtensions
{
    private const float LengthSquaredEpsilon = 1e-12f;

    /// <summary>
    /// Creates a rotation that aligns local forward (<c>-Z</c>) with <paramref name="forward"/>
    /// using <see cref="Vector3.UnitY"/> as the world up reference.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Quaternion LookRotation(Vector3 forward) =>
        LookRotation(forward, Vector3.UnitY);

    /// <summary>
    /// Creates a right-handed Y-up rotation that aligns local forward (<c>-Z</c>) with <paramref name="forward"/>
    /// and local up (<c>+Y</c>) as closely as possible with <paramref name="up"/>.
    /// Safely falls back to <see cref="Quaternion.Identity"/> or an orthogonal reference axis for degenerate inputs.
    /// </summary>
    public static Quaternion LookRotation(Vector3 forward, Vector3 up)
    {
        if (!forward.TryNormalize(out Vector3 f))
        {
            return Quaternion.Identity;
        }

        Vector3 u = up.NormalizeSafe(Vector3.UnitY);
        Vector3 right = Vector3.Cross(f, u);
        if (right.LengthSquared() <= LengthSquaredEpsilon)
        {
            Vector3 fallbackUp = MathF.Abs(f.Y) < 0.999f ? Vector3.UnitY : Vector3.UnitZ;
            right = Vector3.Cross(f, fallbackUp);
        }

        right = Vector3.Normalize(right);
        Vector3 orthoUp = Vector3.Cross(right, f);
        Vector3 back = -f;

        Matrix4x4 rotationMatrix = new(
            right.X, right.Y, right.Z, 0f,
            orthoUp.X, orthoUp.Y, orthoUp.Z, 0f,
            back.X, back.Y, back.Z, 0f,
            0f, 0f, 0f, 1f);

        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(rotationMatrix));
    }

    /// <summary>
    /// Creates the shortest-arc rotation from direction <paramref name="from"/> to direction <paramref name="to"/>.
    /// Handles zero-length, parallel, and anti-parallel (180°) inputs without NaNs.
    /// </summary>
    public static Quaternion FromToRotation(Vector3 from, Vector3 to)
    {
        if (!from.TryNormalize(out Vector3 f) || !to.TryNormalize(out Vector3 t))
        {
            return Quaternion.Identity;
        }

        float dot = Vector3.Dot(f, t);
        if (dot >= 1f - 1e-6f)
        {
            return Quaternion.Identity;
        }

        if (dot <= -1f + 1e-6f)
        {
            Vector3 axis = Vector3.Cross(Vector3.UnitX, f);
            if (axis.LengthSquared() <= 1e-6f)
            {
                axis = Vector3.Cross(Vector3.UnitY, f);
            }

            axis = Vector3.Normalize(axis);
            return Quaternion.CreateFromAxisAngle(axis, MathF.PI);
        }

        Vector3 cross = Vector3.Cross(f, t);
        Quaternion q = new(cross.X, cross.Y, cross.Z, 1f + dot);
        return Quaternion.Normalize(q);
    }

    /// <summary>Returns the unsigned angle in radians in <c>[0, π]</c> between two rotations.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float AngleRadians(this Quaternion a, Quaternion b)
    {
        Quaternion na = NormalizeOrIdentity(a);
        Quaternion nb = NormalizeOrIdentity(b);
        float dot = System.Math.Clamp(MathF.Abs(Quaternion.Dot(na, nb)), 0f, 1f);
        return 2f * MathF.Acos(dot);
    }

    /// <summary>Rotates <paramref name="from"/> toward <paramref name="to"/> by at most <paramref name="maxRadiansDelta"/> radians.</summary>
    public static Quaternion RotateTowards(this Quaternion from, Quaternion to, float maxRadiansDelta)
    {
        Quaternion na = NormalizeOrIdentity(from);
        if (maxRadiansDelta <= 0f || !float.IsFinite(maxRadiansDelta))
        {
            return na;
        }

        Quaternion nb = NormalizeOrIdentity(to);
        float angle = na.AngleRadians(nb);
        if (angle <= 1e-6f || maxRadiansDelta >= angle)
        {
            return nb;
        }

        return Quaternion.Slerp(na, nb, maxRadiansDelta / angle);
    }

    /// <summary>
    /// Decomposes <paramref name="rotation"/> into a <paramref name="swing"/> rotation perpendicular to <paramref name="twistAxis"/>
    /// and a <paramref name="twist"/> rotation around <paramref name="twistAxis"/> such that <c>swing * twist == rotation</c>.
    /// </summary>
    public static void DecomposeSwingTwist(
        this Quaternion rotation,
        Vector3 twistAxis,
        out Quaternion swing,
        out Quaternion twist)
    {
        Quaternion q = NormalizeOrIdentity(rotation);
        if (!twistAxis.TryNormalize(out Vector3 axis))
        {
            swing = q;
            twist = Quaternion.Identity;
            return;
        }

        Vector3 ra = new(q.X, q.Y, q.Z);
        Vector3 projected = axis * Vector3.Dot(ra, axis);
        Quaternion rawTwist = new(projected.X, projected.Y, projected.Z, q.W);

        if (rawTwist.LengthSquared() <= LengthSquaredEpsilon)
        {
            twist = Quaternion.Identity;
            swing = q;
            return;
        }

        twist = Quaternion.Normalize(rawTwist);
        swing = Quaternion.Normalize(q * Quaternion.Conjugate(twist));
    }

    /// <summary>
    /// Converts a rotation quaternion into intrinsic <b>YXZ</b> (yaw-pitch-roll) Euler angles in radians,
    /// where <c>X</c> is pitch around <c>+X</c>, <c>Y</c> is yaw around <c>+Y</c>, and <c>Z</c> is roll around <c>+Z</c>,
    /// matching <see cref="FromEulerAnglesYxz"/> and <see cref="Quaternion.CreateFromYawPitchRoll"/>.
    /// </summary>
    public static Vector3 ToEulerAnglesYxz(this Quaternion q)
    {
        Quaternion n = NormalizeOrIdentity(q);

        // From row-vector rotation matrix M = Rz(roll) * Rx(pitch) * Ry(yaw):
        // M32 = 2*(y*z - w*x) = -sin(pitch)
        float sinPitch = 2f * ((n.W * n.X) - (n.Y * n.Z));

        if (MathF.Abs(sinPitch) >= 1f - 1e-6f)
        {
            float pitch = MathF.CopySign(MathF.PI * 0.5f, sinPitch);
            float yaw = MathF.Atan2(
                2f * ((n.W * n.Y) - (n.X * n.Z)),
                1f - (2f * ((n.Y * n.Y) + (n.Z * n.Z))));
            return new Vector3(pitch, yaw, 0f);
        }

        float p = MathF.Asin(System.Math.Clamp(sinPitch, -1f, 1f));
        float y = MathF.Atan2(
            2f * ((n.X * n.Z) + (n.W * n.Y)),
            1f - (2f * ((n.X * n.X) + (n.Y * n.Y))));
        float r = MathF.Atan2(
            2f * ((n.X * n.Y) + (n.W * n.Z)),
            1f - (2f * ((n.X * n.X) + (n.Z * n.Z))));

        return new Vector3(p, y, r);
    }

    /// <summary>
    /// Creates a unit quaternion from intrinsic <b>YXZ</b> (yaw-pitch-roll) Euler angles in radians,
    /// where <paramref name="radians"/> stores <c>(X = pitch, Y = yaw, Z = roll)</c>,
    /// applying <c>qYaw * qPitch * qRoll</c>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Quaternion FromEulerAnglesYxz(Vector3 radians) =>
        Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(radians.Y, radians.X, radians.Z));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Quaternion NormalizeOrIdentity(Quaternion q)
    {
        float lenSq = q.LengthSquared();
        if (lenSq <= LengthSquaredEpsilon || !float.IsFinite(lenSq))
        {
            return Quaternion.Identity;
        }

        return Quaternion.Normalize(q);
    }
}
