namespace Aibou.Physics;

/// <summary>
/// Identifies a rigid body allocated inside an <see cref="IPhysicsWorld3D"/> or <see cref="IPhysicsWorld2D"/>.
/// </summary>
public readonly record struct PhysicsBodyHandle(ulong Value)
{
    /// <summary>Gets the sentinel value that does not identify a resource.</summary>
    public static PhysicsBodyHandle Invalid => default;
    /// <summary>Reports whether this handle or identifier is assigned and valid.</summary>
    public bool IsValid => Value != 0;
}
