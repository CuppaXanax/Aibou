using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Defines a backend-agnostic 2D rigid-body physics world stepped during <see cref="Aibou.World.TickPhase.FixedPhysics"/>.
/// </summary>
public interface IPhysicsWorld2D : IDisposable
{
    /// <summary>Gets or sets world gravity in units per second squared.</summary>
    Vector2 Gravity { get; set; }
    /// <summary>Gets the body count.</summary>
    int BodyCount { get; }

    /// <summary>Creates a body from <paramref name="desc"/> and returns a handle owned by this physics world.</summary>
    PhysicsBodyHandle CreateBody(in RigidBody2DDesc desc);
    /// <summary>Immediately removes the body and invalidates its handle.</summary>
    void DestroyBody(PhysicsBodyHandle handle);
    /// <summary>Gets the body's world position.</summary>
    Vector2 GetPosition(PhysicsBodyHandle handle);
    /// <summary>Gets the body's world rotation in radians.</summary>
    float GetAngle(PhysicsBodyHandle handle);
    /// <summary>Immediately sets the body's world position and rotation in radians.</summary>
    void SetTransform(PhysicsBodyHandle handle, Vector2 position, float angleRadians);
    /// <summary>Sets a kinematic target pose for the next step; position is in world units, angle in radians, and <paramref name="deltaTimeSeconds"/> in seconds.</summary>
    /// <param name="handle">Handle of the kinematic body to move.</param>
    /// <param name="targetPosition">Target world-space position.</param>
    /// <param name="targetAngleRadians">Target world rotation in radians.</param>
    /// <param name="deltaTimeSeconds">Duration of the upcoming simulation step.</param>
    void MoveKinematic(PhysicsBodyHandle handle, Vector2 targetPosition, float targetAngleRadians, float deltaTimeSeconds);
    /// <summary>Gets the body's linear velocity in units per second.</summary>
    Vector2 GetLinearVelocity(PhysicsBodyHandle handle);
    /// <summary>Sets the body's linear velocity in units per second.</summary>
    void SetLinearVelocity(PhysicsBodyHandle handle, Vector2 velocity);
    /// <summary>Immediately applies an impulse to the specified body.</summary>
    void ApplyImpulse(PhysicsBodyHandle handle, Vector2 impulse);
    /// <summary>Gets the application-defined user data stored with the body.</summary>
    ulong GetUserData(PhysicsBodyHandle handle);
    /// <summary>Tests a ray from <paramref name="origin"/> along <paramref name="direction"/> up to <paramref name="maxDistance"/> world units; returns <see langword="true"/> when a body is hit.</summary>
    /// <param name="origin">Ray origin in world units.</param>
    /// <param name="direction">Ray direction; the backend normalizes it.</param>
    /// <param name="maxDistance">Maximum ray length in world units.</param>
    /// <param name="hit">Receives the closest hit, or the default value when no body is hit.</param>
    bool TryRaycast(Vector2 origin, Vector2 direction, float maxDistance, out RaycastHit2D hit);
    /// <summary>Removes the oldest pending contact event and returns <see langword="false"/> when the queue is empty.</summary>
    bool TryDequeueContactEvent(out ContactEvent2D evt);
    /// <summary>Discards pending contact events that have not yet been returned by <see cref="TryDequeueContactEvent"/>.</summary>
    void DrainContactEvents();
    /// <summary>Advances the physics simulation by the supplied time step in seconds.</summary>
    void Step(float deltaTimeSeconds);
    /// <summary>
    /// Shifts all active 2D bodies by <paramref name="localShiftDelta"/> without altering velocities or waking sleeping bodies.
    /// </summary>
    void ShiftOrigin(Vector2 localShiftDelta);
}
