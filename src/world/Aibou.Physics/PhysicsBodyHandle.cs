namespace Aibou.Physics;

/// <summary>
/// Identifies a rigid body allocated inside an <see cref="IPhysicsWorld3D"/> or <see cref="IPhysicsWorld2D"/>.
/// </summary>
public readonly record struct PhysicsBodyHandle(ulong Value)
{
    public static PhysicsBodyHandle Invalid => default;
    public bool IsValid => Value != 0;
}
