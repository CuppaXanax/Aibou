namespace Aibou.Physics;

/// <summary>
/// Represents an opaque handle to a virtual character controller managed by an <see cref="IPhysicsWorld3D"/> backend.
/// </summary>
public readonly record struct PhysicsCharacterHandle(ulong Value)
{
    /// <summary>
    /// Gets an invalid character handle representing no character.
    /// </summary>
    public static readonly PhysicsCharacterHandle Invalid;

    /// <summary>Returns <see langword="true"/> when <see cref="Value"/> is nonzero; this does not verify that the character is still registered in a physics world.</summary>
    public bool IsValid => Value != 0;
}
