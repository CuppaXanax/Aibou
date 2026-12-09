namespace Aibou.Physics;

/// <summary>
/// Specifies how a physics body responds to forces and collisions.
/// </summary>
public enum BodyMotionType : byte
{
    Static = 0,
    Kinematic = 1,
    Dynamic = 2
}
