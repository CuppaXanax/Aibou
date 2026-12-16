namespace Aibou.Physics;

/// <summary>
/// Identifies a constraint or joint allocated inside an <see cref="IPhysicsWorld3D"/>.
/// </summary>
public readonly record struct PhysicsConstraintHandle(ulong Value)
{
    /// <summary>Gets the sentinel value that does not identify a resource.</summary>
    public static PhysicsConstraintHandle Invalid => default;
    /// <summary>Returns <see langword="true"/> when <see cref="Value"/> is nonzero; this does not verify that the constraint is still registered in a physics world.</summary>
    public bool IsValid => Value != 0;
}
