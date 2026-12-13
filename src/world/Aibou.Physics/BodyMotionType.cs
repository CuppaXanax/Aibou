namespace Aibou.Physics;

/// <summary>
/// Specifies how a physics body responds to forces and collisions.
/// </summary>
public enum BodyMotionType : byte
{
    /// <summary>The static option.</summary>
    Static = 0,
    /// <summary>The kinematic option.</summary>
    Kinematic = 1,
    /// <summary>The dynamic option.</summary>
    Dynamic = 2
}
