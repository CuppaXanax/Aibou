namespace Aibou.Physics;

/// <summary>
/// Identifies a rigid body allocated inside an <see cref="IPhysicsWorld3D"/> or <see cref="IPhysicsWorld2D"/>.
/// </summary>
public readonly record struct PhysicsBodyHandle(ulong Value)
{
    /// <summary>Gets the sentinel value that does not identify a resource.</summary>
    public static PhysicsBodyHandle Invalid => default;
    /// <summary>Returns <see langword="true"/> when <see cref="Value"/> is nonzero; this does not verify that the body is still registered in a physics world.</summary>
    public bool IsValid => Value != 0;
}
