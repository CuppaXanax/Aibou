using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Unmanaged ECS component binding an entity to a virtual character controller in <see cref="IPhysicsWorld3D"/> with previous/current pose storage for render interpolation.
/// </summary>
public struct CharacterController3DData
{
    public PhysicsCharacterHandle Character;
    public Vector3 DesiredVelocity;
    public CharacterGroundState GroundState;
    public Vector3 PreviousPosition;
    public Vector3 CurrentPosition;
    public byte HasPreviousPose;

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
