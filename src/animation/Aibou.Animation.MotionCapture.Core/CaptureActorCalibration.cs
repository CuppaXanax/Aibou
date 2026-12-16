using System.Numerics;

namespace Aibou.Animation.MotionCapture;

/// <summary>Per-actor capture calibration retained with a take.</summary>
public readonly record struct CaptureActorCalibration
{
    /// <summary>Creates calibration values for an actor.</summary>
    public CaptureActorCalibration(string actorId, Vector3 positionOffset, Quaternion rotationOffset, float unitScale)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
        if (!float.IsFinite(positionOffset.X) || !float.IsFinite(positionOffset.Y) || !float.IsFinite(positionOffset.Z) ||
            !float.IsFinite(rotationOffset.X) || !float.IsFinite(rotationOffset.Y) ||
            !float.IsFinite(rotationOffset.Z) || !float.IsFinite(rotationOffset.W) ||
            !float.IsFinite(rotationOffset.LengthSquared()) || rotationOffset.LengthSquared() < 1e-12f ||
            !float.IsFinite(unitScale) || unitScale <= 0f)
        {
            throw new ArgumentException("Calibration values must be finite and unit scale must be positive.");
        }

        ActorId = actorId;
        PositionOffset = positionOffset;
        RotationOffset = Quaternion.Normalize(rotationOffset);
        UnitScale = unitScale;
    }

    /// <summary>Gets the actor identifier.</summary>
    public string ActorId { get; }
    /// <summary>Gets the position offset.</summary>
    public Vector3 PositionOffset { get; }
    /// <summary>Gets the rotation offset.</summary>
    public Quaternion RotationOffset { get; }
    /// <summary>Gets the unit scale.</summary>
    public float UnitScale { get; }
}
