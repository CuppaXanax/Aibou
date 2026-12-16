using System.Numerics;

namespace Aibou.Animation.MotionCapture;

/// <summary>One named local-space bone transform from a captured performer.</summary>
public readonly record struct CaptureBonePose(string Name, Vector3 Position, Quaternion Rotation, Vector3 Scale)
{
    /// <summary>Creates a validated bone transform.</summary>
    public static CaptureBonePose Create(string name, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!IsFinite(position) || !IsFinite(rotation) || !IsFinite(scale) ||
            !float.IsFinite(rotation.LengthSquared()) || rotation.LengthSquared() < 1e-12f ||
            scale.X == 0f || scale.Y == 0f || scale.Z == 0f)
        {
            throw new ArgumentException("Bone transforms must be finite, have a nonzero rotation and nonzero scale.");
        }

        return new CaptureBonePose(name, position, Quaternion.Normalize(rotation), scale);
    }

    private static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    private static bool IsFinite(Quaternion q) =>
        float.IsFinite(q.X) && float.IsFinite(q.Y) && float.IsFinite(q.Z) && float.IsFinite(q.W);
}
