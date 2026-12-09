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

    public static CameraData CreatePrimary(Vector3 lookAtTarget = default, float fovYRadians = MathF.PI / 3.5f) => new()
    {
        LookAtTarget = lookAtTarget,
        FovYRadians = fovYRadians,
        IsPrimary = 1
    };
}
