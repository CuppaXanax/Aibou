using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Unmanaged ECS component binding an entity to a virtual character controller in <see cref="IPhysicsWorld3D"/> with previous/current pose storage for render interpolation.
/// </summary>
public struct CharacterController3DData
{
    /// <summary>The character.</summary>
    public PhysicsCharacterHandle Character;
    /// <summary>The desired velocity.</summary>
    public Vector3 DesiredVelocity;
    /// <summary>The ground state.</summary>
    public CharacterGroundState GroundState;
    /// <summary>The previous position.</summary>
    public Vector3 PreviousPosition;
    /// <summary>The current position.</summary>
    public Vector3 CurrentPosition;
    /// <summary>The has previous pose.</summary>
    public byte HasPreviousPose;

    /// <summary>Initializes a new instance of <see cref="CharacterController3DData"/>.</summary>
    public CharacterController3DData(PhysicsCharacterHandle character, Vector3 initialPosition)
    {
        Character = character;
        DesiredVelocity = Vector3.Zero;
        GroundState = CharacterGroundState.InAir;
        PreviousPosition = initialPosition;
        CurrentPosition = initialPosition;
        HasPreviousPose = 1;
    }
}
