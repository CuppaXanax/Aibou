using System.Numerics;

namespace Aibou.Cinematics.Animation;

/// <summary>Camera transform and vertical field of view sampled from a prepared rig.</summary>
public readonly struct CameraPose
{
    /// <summary>Creates a camera pose from position, orientation and vertical field of view.</summary>
    public CameraPose(Vector3 position, Quaternion rotation, float verticalFieldOfView)
        : this(position, rotation, CameraLens.FromVerticalFieldOfView(verticalFieldOfView))
    {
    }

    /// <summary>Creates a camera pose with physical filmback and lens controls.</summary>
    public CameraPose(Vector3 position, Quaternion rotation, CameraLens lens)
    {
        Position = position;
        Rotation = rotation;
        Lens = lens;
    }

    /// <summary>Gets the camera position.</summary>
    public Vector3 Position { get; }

    /// <summary>Gets the camera orientation.</summary>
    public Quaternion Rotation { get; }

    /// <summary>Gets the vertical field of view in degrees.</summary>
    public CameraLens Lens { get; }

    /// <summary>Gets the derived vertical field of view in degrees.</summary>
    public float VerticalFieldOfView => Lens.VerticalFieldOfView;

    /// <summary>Validates and normalizes a camera pose.</summary>
    public CameraPose Normalize()
    {
        if (!IsFinite(Position) || !IsFinite(Rotation) || Rotation.LengthSquared() < 1e-12f)
        {
            throw new ArgumentOutOfRangeException(nameof(CameraPose), "Camera pose values must be finite and have a valid field of view and rotation.");
        }

        return new(Position, Quaternion.Normalize(Rotation), Lens.Validate());
    }

    private static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    private static bool IsFinite(Quaternion value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z) && float.IsFinite(value.W);
}
