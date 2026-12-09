using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Defines a backend-agnostic 3D rigid-body physics world stepped during <see cref="Aibou.World.TickPhase.FixedPhysics"/>.
/// </summary>
public interface IPhysicsWorld3D : IDisposable
{
    Vector3 Gravity { get; set; }
    int BodyCount { get; }

    PhysicsBodyHandle CreateBody(in RigidBody3DDesc desc);
    void DestroyBody(PhysicsBodyHandle handle);
    Vector3 GetPosition(PhysicsBodyHandle handle);
    Quaternion GetRotation(PhysicsBodyHandle handle);
    void SetLinearVelocity(PhysicsBodyHandle handle, Vector3 velocity);
    bool TryRaycast(Vector3 origin, Vector3 direction, float maxDistance, out RaycastHit3D hit);
    void Step(float deltaTimeSeconds);
}
