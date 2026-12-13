using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Defines a backend-agnostic 2D rigid-body physics world stepped during <see cref="Aibou.World.TickPhase.FixedPhysics"/>.
/// </summary>
public interface IPhysicsWorld2D : IDisposable
{
    /// <summary>Gets or sets the gravity.</summary>
    Vector2 Gravity { get; set; }
    /// <summary>Gets the body count.</summary>
    int BodyCount { get; }

    /// <summary>Creates body.</summary>
    PhysicsBodyHandle CreateBody(in RigidBody2DDesc desc);
    /// <summary>Destroys body.</summary>
    void DestroyBody(PhysicsBodyHandle handle);
    /// <summary>Gets the position.</summary>
    Vector2 GetPosition(PhysicsBodyHandle handle);
    /// <summary>Gets the angle.</summary>
    float GetAngle(PhysicsBodyHandle handle);
    /// <summary>Sets the transform.</summary>
    void SetTransform(PhysicsBodyHandle handle, Vector2 position, float angleRadians);
    /// <summary>Performs the move kinematic operation.</summary>
    void MoveKinematic(PhysicsBodyHandle handle, Vector2 targetPosition, float targetAngleRadians, float deltaTimeSeconds);
    /// <summary>Gets the linear velocity.</summary>
    Vector2 GetLinearVelocity(PhysicsBodyHandle handle);
    /// <summary>Sets the linear velocity.</summary>
    void SetLinearVelocity(PhysicsBodyHandle handle, Vector2 velocity);
    /// <summary>Performs the apply impulse operation.</summary>
    void ApplyImpulse(PhysicsBodyHandle handle, Vector2 impulse);
    /// <summary>Gets the user data.</summary>
    ulong GetUserData(PhysicsBodyHandle handle);
    /// <summary>Attempts to raycast.</summary>
    bool TryRaycast(Vector2 origin, Vector2 direction, float maxDistance, out RaycastHit2D hit);
    /// <summary>Attempts to dequeue contact event.</summary>
    bool TryDequeueContactEvent(out ContactEvent2D evt);
    /// <summary>Performs the drain contact events operation.</summary>
    void DrainContactEvents();
    /// <summary>Performs the step operation.</summary>
    void Step(float deltaTimeSeconds);
    /// <summary>
    /// Shifts all active 2D bodies by <paramref name="localShiftDelta"/> without altering velocities or waking sleeping bodies.
    /// </summary>
    void ShiftOrigin(Vector2 localShiftDelta);
}
