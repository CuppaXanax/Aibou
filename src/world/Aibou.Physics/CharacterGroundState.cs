namespace Aibou.Physics;

/// <summary>
/// Describes the current ground support state of a 3D virtual character controller.
/// </summary>
public enum CharacterGroundState : byte
{
    /// <summary>
    /// The character is standing on a walkable surface whose slope is within the maximum slope angle.
    /// </summary>
    OnGround = 0,

    /// <summary>
    /// The character is touching a surface whose slope exceeds the maximum walkable slope angle.
    /// </summary>
    OnSteepGround = 1,

    /// <summary>
    /// The character is touching an object that does not provide upward ground support.
    /// </summary>
    NotSupported = 2,

    /// <summary>
    /// The character is airborne with no ground contact.
    /// </summary>
    InAir = 3
}
