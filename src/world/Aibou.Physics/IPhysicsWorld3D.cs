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
    int ConstraintCount { get; }

    PhysicsBodyHandle CreateBody(in RigidBody3DDesc desc);
    void DestroyBody(PhysicsBodyHandle handle);
    bool IsAwake(PhysicsBodyHandle handle);
    Vector3 GetPosition(PhysicsBodyHandle handle);
    Quaternion GetRotation(PhysicsBodyHandle handle);
    Vector3 GetLinearVelocity(PhysicsBodyHandle handle);
    void SetLinearVelocity(PhysicsBodyHandle handle, Vector3 velocity);
    void AddForce(PhysicsBodyHandle handle, Vector3 force);
    void AddImpulse(PhysicsBodyHandle handle, Vector3 impulse);
    void AddAngularImpulse(PhysicsBodyHandle handle, Vector3 angularImpulse);

    PhysicsConstraintHandle CreateDistanceConstraint(in DistanceConstraint3DDesc desc);
    PhysicsConstraintHandle CreateHingeConstraint(in HingeConstraint3DDesc desc);
    PhysicsConstraintHandle CreatePointConstraint(in PointConstraint3DDesc desc);
    void DestroyConstraint(PhysicsConstraintHandle handle);

    bool TryDequeueContactEvent(out ContactEvent3D contactEvent);
    bool TryRaycast(Vector3 origin, Vector3 direction, float maxDistance, out RaycastHit3D hit);
    void Step(float deltaTimeSeconds);
}
