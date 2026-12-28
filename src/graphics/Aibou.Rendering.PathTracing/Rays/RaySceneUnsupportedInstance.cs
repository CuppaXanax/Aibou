namespace Aibou.Rendering.Rays;

/// <summary>An active render instance omitted from a ray scene snapshot.</summary>
public readonly record struct RaySceneUnsupportedInstance(
    uint InstanceId,
    uint MaterialId,
    RaySceneUnsupportedReason Reason);
