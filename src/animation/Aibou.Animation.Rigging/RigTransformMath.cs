using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Core.Math;

namespace Aibou.Animation.Rigging;

internal static class RigTransformMath
{
    private const float LengthSquaredEpsilon = 1e-12f;
    private const float ScaleEpsilon = 1e-6f;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Quaternion NormalizeOrIdentity(Quaternion q)
    {
        float lenSq = q.LengthSquared();
        if (lenSq <= LengthSquaredEpsilon || !float.IsFinite(lenSq))
        {
            return Quaternion.Identity;
        }

        return Quaternion.Normalize(q);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Transform Compose(in Transform parent, in Transform local)
    {
        Quaternion parentRot = NormalizeOrIdentity(parent.Rotation);
        Quaternion localRot = NormalizeOrIdentity(local.Rotation);
        return new Transform(
            parent.Position + Vector3.Transform(local.Position * parent.Scale, parentRot),
            NormalizeOrIdentity(parentRot * localRot),
            parent.Scale * local.Scale);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Transform InverseCompose(in Transform parent, in Transform global)
    {
        Quaternion parentRot = NormalizeOrIdentity(parent.Rotation);
        Quaternion invParentRot = Quaternion.Conjugate(parentRot);
        Vector3 invScale = new(SafeInverse(parent.Scale.X), SafeInverse(parent.Scale.Y), SafeInverse(parent.Scale.Z));

        Vector3 localPos = Vector3.Transform(global.Position - parent.Position, invParentRot) * invScale;
        Quaternion localRot = NormalizeOrIdentity(invParentRot * NormalizeOrIdentity(global.Rotation));
        Vector3 localScale = global.Scale * invScale;
        return new Transform(localPos, localRot, localScale);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Transform Invert(in Transform t)
    {
        Quaternion invRot = Quaternion.Conjugate(NormalizeOrIdentity(t.Rotation));
        Vector3 invScale = new(SafeInverse(t.Scale.X), SafeInverse(t.Scale.Y), SafeInverse(t.Scale.Z));
        Vector3 invPos = Vector3.Transform(-t.Position, invRot) * invScale;
        return new Transform(invPos, invRot, invScale);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Transform Lerp(in Transform a, in Transform b, float t)
    {
        float clamped = System.Math.Clamp(t, 0f, 1f);
        return new Transform(
            Vector3.Lerp(a.Position, b.Position, clamped),
            NormalizeOrIdentity(Quaternion.Slerp(NormalizeOrIdentity(a.Rotation), NormalizeOrIdentity(b.Rotation), clamped)),
            Vector3.Lerp(a.Scale, b.Scale, clamped));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 ClampVector3(Vector3 value, Vector3 min, Vector3 max) =>
        new(
            ClampFinite(value.X, min.X, max.X),
            ClampFinite(value.Y, min.Y, max.Y),
            ClampFinite(value.Z, min.Z, max.Z));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ClampFinite(float value, float min, float max)
    {
        if (!float.IsFinite(value))
        {
            return 0f;
        }

        if (min > max)
        {
            return value;
        }

        if (value < min)
        {
            return min;
        }

        if (value > max)
        {
            return max;
        }

        return value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float SafeInverse(float s) =>
        MathF.Abs(s) > ScaleEpsilon && float.IsFinite(s) ? 1f / s : 0f;
}
