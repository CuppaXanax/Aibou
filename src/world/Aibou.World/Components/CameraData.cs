using System.Numerics;

namespace Aibou.World.Components;

/// <summary>
/// Stores camera view parameters attached to an entity and synchronized to RenderScene during <see cref="TickPhase.RenderSync"/>.
/// </summary>
public struct CameraData
{
    /// <summary>The look at target.</summary>
    public Vector3 LookAtTarget;
    /// <summary>The FOV y radians.</summary>
    public float FovYRadians;
    /// <summary>The is primary.</summary>
    public byte IsPrimary;
    /// <summary>The orientation.</summary>
    public CameraOrientationMode Orientation;
    /// <summary>The near plane.</summary>
    public float NearPlane;
    /// <summary>The far plane.</summary>
    public float FarPlane;

    /// <summary>Creates primary.</summary>
    public static CameraData CreatePrimary(Vector3 lookAtTarget = default, float fovYRadians = MathF.PI / 3.5f) => new()
    {
        LookAtTarget = lookAtTarget,
        FovYRadians = fovYRadians,
        IsPrimary = 1,
        Orientation = CameraOrientationMode.LookAtTarget
    };

    /// <summary>Creates first person.</summary>
    public static CameraData CreateFirstPerson(float fovYRadians = 1.4f, float near = 0.03f, float far = 500f) => new()
    {
        FovYRadians = fovYRadians,
        IsPrimary = 1,
        Orientation = CameraOrientationMode.EntityRotation,
        NearPlane = near,
        FarPlane = far
    };
}
