namespace Aibou.Physics;

/// <summary>
/// Identifies a constraint or joint allocated inside an <see cref="IPhysicsWorld3D"/>.
/// </summary>
public readonly record struct PhysicsConstraintHandle(ulong Value)
{
    public static PhysicsConstraintHandle Invalid => default;
    public bool IsValid => Value != 0;
}
