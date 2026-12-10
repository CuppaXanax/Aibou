using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Defines a backend-agnostic 3D rigid-body physics world stepped during <see cref="Aibou.World.TickPhase.FixedPhysics"/>.
/// </summary>
public interface IPhysicsWorld3D : IDisposable
{
    Vector3 Gravity { get; set; }
    int BodyCount { get; }
    int ActiveBodyCount { get; }
    int ActiveSoftBodyCount { get; }
    int ConstraintCount { get; }

    PhysicsBodyHandle CreateBody(in RigidBody3DDesc desc);
    PhysicsBodyHandle CreateTriangleMeshBody(ReadOnlySpan<Vector3> vertices, ReadOnlySpan<uint> indices, Vector3 position, Quaternion rotation, float friction = 0.5f, float restitution = 0.1f, byte layer = 0, ulong userData = 0);
    PhysicsBodyHandle CreateConvexHullBody(ReadOnlySpan<Vector3> points, BodyMotionType motionType, Vector3 position, Quaternion rotation, float friction = 0.5f, float restitution = 0.1f, byte layer = 0, ulong userData = 0);
    PhysicsBodyHandle CreateSoftBodyCloth(in SoftBodyCloth3DDesc desc);
    void DestroyBody(PhysicsBodyHandle handle);
    bool IsAwake(PhysicsBodyHandle handle);
    Vector3 GetPosition(PhysicsBodyHandle handle);
    Quaternion GetRotation(PhysicsBodyHandle handle);
    void SetPositionAndRotation(PhysicsBodyHandle handle, Vector3 position, Quaternion rotation);
    Vector3 GetLinearVelocity(PhysicsBodyHandle handle);
    void SetLinearVelocity(PhysicsBodyHandle handle, Vector3 velocity);
    Vector3 GetAngularVelocity(PhysicsBodyHandle handle);
    void SetAngularVelocity(PhysicsBodyHandle handle, Vector3 angularVelocity);
    void MoveKinematic(PhysicsBodyHandle handle, Vector3 targetPosition, Quaternion targetRotation, float deltaTimeSeconds);
    void SetGravityFactor(PhysicsBodyHandle handle, float gravityFactor);
    void ActivateBody(PhysicsBodyHandle handle);
    ulong GetUserData(PhysicsBodyHandle handle);
    void AddForce(PhysicsBodyHandle handle, Vector3 force);
    void AddImpulse(PhysicsBodyHandle handle, Vector3 impulse);
    void AddAngularImpulse(PhysicsBodyHandle handle, Vector3 angularImpulse);

    void SetLayerCollision(byte layerA, byte layerB, bool enabled);
    void IgnoreCollision(PhysicsBodyHandle bodyA, PhysicsBodyHandle bodyB, bool ignore);

    PhysicsCharacterHandle CreateCharacter(in Character3DDesc desc);
    void UpdateCharacter(PhysicsCharacterHandle handle, float deltaTimeSeconds, Vector3 desiredVelocity);
    Vector3 GetCharacterPosition(PhysicsCharacterHandle handle);
    void SetCharacterPosition(PhysicsCharacterHandle handle, Vector3 position);
    Vector3 GetCharacterVelocity(PhysicsCharacterHandle handle);
    void SetCharacterVelocity(PhysicsCharacterHandle handle, Vector3 velocity);
    CharacterGroundState GetGroundState(PhysicsCharacterHandle handle);
    void SetCharacterUp(PhysicsCharacterHandle handle, Vector3 up);
    PhysicsBodyHandle GetCharacterInnerBody(PhysicsCharacterHandle handle);
    void DestroyCharacter(PhysicsCharacterHandle handle);

    PhysicsConstraintHandle CreateDistanceConstraint(in DistanceConstraint3DDesc desc);
    PhysicsConstraintHandle CreateHingeConstraint(in HingeConstraint3DDesc desc);
    PhysicsConstraintHandle CreatePointConstraint(in PointConstraint3DDesc desc);
    PhysicsConstraintHandle CreateSwingTwistConstraint(in SwingTwistConstraint3DDesc desc);
    void DestroyConstraint(PhysicsConstraintHandle handle);

    bool TryDequeueContactEvent(out ContactEvent3D contactEvent);
    void DrainContactEvents();
    bool TryRaycast(Vector3 origin, Vector3 direction, float maxDistance, out RaycastHit3D hit);
    bool TryRaycast(Vector3 origin, Vector3 direction, float maxDistance, in RaycastFilter3D filter, out RaycastHit3D hit);
    void Step(float deltaTimeSeconds);
}
