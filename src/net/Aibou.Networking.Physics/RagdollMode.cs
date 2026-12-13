namespace Aibou.Networking.Physics;

/// <summary>
/// Describes the high-level control mode of a replicated active ragdoll.
/// </summary>
public enum RagdollMode : byte
{
    /// <summary>Kinematic animation playback with ragdoll simulation inactive.</summary>
    Animated = 0,

    /// <summary>Physics-driven active ragdoll tracking an animation pose via joint drives.</summary>
    Active = 1,

    /// <summary>Knocked-out or limp ragdoll with joint drives disabled.</summary>
    Limp = 2,

    /// <summary>Active ragdoll holding or grabbing a world body or another character.</summary>
    Grabbing = 3,

    /// <summary>Active ragdoll blending from limp back to a standing animated pose.</summary>
    GetUp = 4
}
