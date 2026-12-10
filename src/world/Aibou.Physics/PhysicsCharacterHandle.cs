namespace Aibou.Physics;

/// <summary>
/// Represents an opaque handle to a virtual character controller managed by an <see cref="IPhysicsWorld3D"/> backend.
/// </summary>
public readonly record struct PhysicsCharacterHandle(ulong Value)
{
    /// <summary>
    /// Gets an invalid character handle representing no character.
    /// </summary>
    public static readonly PhysicsCharacterHandle Invalid = default;

    /// <summary>
    /// Gets a value indicating whether this handle refers to a created character.
    /// </summary>
    public bool IsValid => Value != 0;
}
