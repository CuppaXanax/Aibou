namespace Aibou.World.Components;

/// <summary>
/// Specifies how a <see cref="CameraData"/> component derives its view direction and up vector.
/// </summary>
public enum CameraOrientationMode : byte
{
    /// <summary>
    /// Orients the camera toward <see cref="CameraData.LookAtTarget"/> with a world-up vector.
    /// </summary>
    LookAtTarget = 0,

    /// <summary>
    /// Derives the camera forward and up vectors directly from the entity's resolved world transform matrix.
    /// </summary>
    EntityRotation = 1
}
