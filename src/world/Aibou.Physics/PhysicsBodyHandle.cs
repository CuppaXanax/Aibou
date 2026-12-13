namespace Aibou.Physics;

/// <summary>
/// Identifies a rigid body allocated inside an <see cref="IPhysicsWorld3D"/> or <see cref="IPhysicsWorld2D"/>.
/// </summary>
public readonly record struct PhysicsBodyHandle(ulong Value)
{
    /// <summary>Gets the invalid.</summary>
    public static PhysicsBodyHandle Invalid => default;
    /// <summary>Gets the is valid.</summary>
    public bool IsValid => Value != 0;
}
