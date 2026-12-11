using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Defines a backend-agnostic 2D rigid-body physics world stepped during <see cref="Aibou.World.TickPhase.FixedPhysics"/>.
/// </summary>
public interface IPhysicsWorld2D : IDisposable
{
    Vector2 Gravity { get; set; }
    int BodyCount { get; }

    PhysicsBodyHandle CreateBody(in RigidBody2DDesc desc);
    void DestroyBody(PhysicsBodyHandle handle);
    Vector2 GetPosition(PhysicsBodyHandle handle);
    float GetAngle(PhysicsBodyHandle handle);
    void SetTransform(PhysicsBodyHandle handle, Vector2 position, float angleRadians);
    void MoveKinematic(PhysicsBodyHandle handle, Vector2 targetPosition, float targetAngleRadians, float deltaTimeSeconds);
    Vector2 GetLinearVelocity(PhysicsBodyHandle handle);
    void SetLinearVelocity(PhysicsBodyHandle handle, Vector2 velocity);
    void ApplyImpulse(PhysicsBodyHandle handle, Vector2 impulse);
    ulong GetUserData(PhysicsBodyHandle handle);
    bool TryRaycast(Vector2 origin, Vector2 direction, float maxDistance, out RaycastHit2D hit);
    bool TryDequeueContactEvent(out ContactEvent2D evt);
    void DrainContactEvents();
    void Step(float deltaTimeSeconds);
}
