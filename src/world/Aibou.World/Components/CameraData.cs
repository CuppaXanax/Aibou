using System.Numerics;

namespace Aibou.World.Components;

/// <summary>
/// Stores camera view parameters attached to an entity and synchronized to <see cref="Aibou.Rendering.RenderScene"/> during <see cref="TickPhase.RenderSync"/>.
/// </summary>
public struct CameraData
{
    public Vector3 LookAtTarget;
    public float FovYRadians;
    public byte IsPrimary;
    public CameraOrientationMode Orientation;
    public float NearPlane;
    public float FarPlane;

    public static CameraData CreatePrimary(Vector3 lookAtTarget = default, float fovYRadians = MathF.PI / 3.5f) => new()
    {
        LookAtTarget = lookAtTarget,
        FovYRadians = fovYRadians,
        IsPrimary = 1,
        Orientation = CameraOrientationMode.LookAtTarget
    };

    public static CameraData CreateFirstPerson(float fovYRadians = 1.4f, float near = 0.03f, float far = 500f) => new()
    {
        FovYRadians = fovYRadians,
        IsPrimary = 1,
        Orientation = CameraOrientationMode.EntityRotation,
        NearPlane = near,
        FarPlane = far
    };
}
