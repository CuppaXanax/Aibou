namespace Aibou.Physics;

/// <summary>
/// Identifies a constraint or joint allocated inside an <see cref="IPhysicsWorld3D"/>.
/// </summary>
public readonly record struct PhysicsConstraintHandle(ulong Value)
{
    /// <summary>Gets the invalid.</summary>
    public static PhysicsConstraintHandle Invalid => default;
    /// <summary>Gets the is valid.</summary>
    public bool IsValid => Value != 0;
}
