using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Defines a backend-agnostic 3D rigid-body physics world stepped during <see cref="Aibou.World.TickPhase.FixedPhysics"/>.
/// </summary>
public interface IPhysicsWorld3D : IDisposable
{
    /// <summary>Gets or sets world gravity in units per second squared.</summary>
    Vector3 Gravity { get; set; }
    /// <summary>Gets the body count.</summary>
    int BodyCount { get; }
    /// <summary>Gets the active body count.</summary>
    int ActiveBodyCount { get; }
    /// <summary>Gets the active soft body count.</summary>
    int ActiveSoftBodyCount { get; }
    /// <summary>Gets the constraint count.</summary>
    int ConstraintCount { get; }

    /// <summary>Creates a rigid body from <paramref name="desc"/> and returns a handle owned by this physics world.</summary>
    PhysicsBodyHandle CreateBody(in RigidBody3DDesc desc);
    /// <summary>Creates a triangle-mesh rigid body from world-space vertices and indices.</summary>
    PhysicsBodyHandle CreateTriangleMeshBody(ReadOnlySpan<Vector3> vertices, ReadOnlySpan<uint> indices, Vector3 position, Quaternion rotation, float friction = 0.5f, float restitution = 0.1f, byte layer = 0, ulong userData = 0);
    /// <summary>Creates a convex rigid body from the supplied points and motion type.</summary>
    PhysicsBodyHandle CreateConvexHullBody(ReadOnlySpan<Vector3> points, BodyMotionType motionType, Vector3 position, Quaternion rotation, float friction = 0.5f, float restitution = 0.1f, byte layer = 0, ulong userData = 0);
    /// <summary>Creates a cloth soft body from the supplied mesh and simulation parameters.</summary>
    PhysicsBodyHandle CreateSoftBodyCloth(in SoftBodyCloth3DDesc desc);
    /// <summary>Immediately removes the body and invalidates its handle.</summary>
    void DestroyBody(PhysicsBodyHandle handle);
    /// <summary>Reports whether the body is awake and participating in simulation.</summary>
    bool IsAwake(PhysicsBodyHandle handle);
    /// <summary>Gets the body's world position.</summary>
    Vector3 GetPosition(PhysicsBodyHandle handle);
    /// <summary>Gets the body's world rotation as a quaternion.</summary>
    Quaternion GetRotation(PhysicsBodyHandle handle);
    /// <summary>Immediately sets the body's world position and rotation.</summary>
    void SetPositionAndRotation(PhysicsBodyHandle handle, Vector3 position, Quaternion rotation);
    /// <summary>Gets the body's linear velocity in units per second.</summary>
    Vector3 GetLinearVelocity(PhysicsBodyHandle handle);
    /// <summary>Sets the body's linear velocity in units per second.</summary>
    void SetLinearVelocity(PhysicsBodyHandle handle, Vector3 velocity);
    /// <summary>Gets the body's angular velocity in radians per second.</summary>
    Vector3 GetAngularVelocity(PhysicsBodyHandle handle);
    /// <summary>Sets the body's angular velocity in radians per second.</summary>
    void SetAngularVelocity(PhysicsBodyHandle handle, Vector3 angularVelocity);
    /// <summary>Sets a kinematic target pose for the next step; <paramref name="deltaTimeSeconds"/> is measured in seconds.</summary>
    /// <param name="handle">Handle of the kinematic body to move.</param>
    /// <param name="targetPosition">Target world-space position in world units.</param>
    /// <param name="targetRotation">Target world-space orientation.</param>
    /// <param name="deltaTimeSeconds">Duration of the upcoming simulation step.</param>
    void MoveKinematic(PhysicsBodyHandle handle, Vector3 targetPosition, Quaternion targetRotation, float deltaTimeSeconds);
    /// <summary>Sets the gravity factor.</summary>
    void SetGravityFactor(PhysicsBodyHandle handle, float gravityFactor);
    /// <summary>Wakes the body so it participates in simulation.</summary>
    void ActivateBody(PhysicsBodyHandle handle);
    /// <summary>Deactivates (puts to sleep) the specified body.</summary>
    void DeactivateBody(PhysicsBodyHandle handle);
    /// <summary>Reads the position, rotation, velocities, and sleep state of a batch of bodies without allocating.</summary>
    void ReadBodyStates(ReadOnlySpan<PhysicsBodyHandle> bodies, Span<BodyState> states);
    /// <summary>Reads poses for a batch of bodies without allocating; results are aligned with <paramref name="bodies"/>.</summary>
    void ReadDynamicBodyTransforms(ReadOnlySpan<PhysicsBodyHandle> bodies, Span<PhysicsBodyTransform3D> transforms)
    {
        if (transforms.Length < bodies.Length)
        {
            throw new ArgumentException("Destination transforms span must be at least as long as bodies span.", nameof(transforms));
        }

        for (int i = 0; i < bodies.Length; i++)
        {
            PhysicsBodyHandle handle = bodies[i];
            transforms[i] = handle.IsValid && IsAwake(handle)
                ? new PhysicsBodyTransform3D(GetPosition(handle), GetRotation(handle), true)
                : default;
        }
    }
    /// <summary>Writes the position, rotation, velocities, and sleep state of a batch of bodies without allocating.</summary>
    void WriteBodyStates(ReadOnlySpan<PhysicsBodyHandle> bodies, ReadOnlySpan<BodyState> states);
    /// <summary>Gets the application-defined user data stored with the body.</summary>
    ulong GetUserData(PhysicsBodyHandle handle);
    /// <summary>Adds force.</summary>
    void AddForce(PhysicsBodyHandle handle, Vector3 force);
    /// <summary>Adds impulse.</summary>
    void AddImpulse(PhysicsBodyHandle handle, Vector3 impulse);
    /// <summary>Adds angular impulse.</summary>
    void AddAngularImpulse(PhysicsBodyHandle handle, Vector3 angularImpulse);

    /// <summary>Sets the layer collision.</summary>
    void SetLayerCollision(byte layerA, byte layerB, bool enabled);
    /// <summary>Enables or disables collision filtering between the specified bodies.</summary>
    void IgnoreCollision(PhysicsBodyHandle bodyA, PhysicsBodyHandle bodyB, bool ignore);

    /// <summary>Creates character.</summary>
    PhysicsCharacterHandle CreateCharacter(in Character3DDesc desc);
    /// <summary>Updates character.</summary>
    void UpdateCharacter(PhysicsCharacterHandle handle, float deltaTimeSeconds, Vector3 desiredVelocity);
    /// <summary>Gets the character position.</summary>
    Vector3 GetCharacterPosition(PhysicsCharacterHandle handle);
    /// <summary>Sets the character position.</summary>
    void SetCharacterPosition(PhysicsCharacterHandle handle, Vector3 position);
    /// <summary>Gets the character velocity.</summary>
    Vector3 GetCharacterVelocity(PhysicsCharacterHandle handle);
    /// <summary>Sets the character velocity.</summary>
    void SetCharacterVelocity(PhysicsCharacterHandle handle, Vector3 velocity);
    /// <summary>Gets the ground state.</summary>
    CharacterGroundState GetGroundState(PhysicsCharacterHandle handle);
    /// <summary>Sets the character up.</summary>
    void SetCharacterUp(PhysicsCharacterHandle handle, Vector3 up);
    /// <summary>Gets the character inner body.</summary>
    PhysicsBodyHandle GetCharacterInnerBody(PhysicsCharacterHandle handle);
    /// <summary>Destroys character.</summary>
    void DestroyCharacter(PhysicsCharacterHandle handle);

    /// <summary>Creates distance constraint.</summary>
    PhysicsConstraintHandle CreateDistanceConstraint(in DistanceConstraint3DDesc desc);
    /// <summary>Creates hinge constraint.</summary>
    PhysicsConstraintHandle CreateHingeConstraint(in HingeConstraint3DDesc desc);
    /// <summary>Creates point constraint.</summary>
    PhysicsConstraintHandle CreatePointConstraint(in PointConstraint3DDesc desc);
    /// <summary>Creates swing twist constraint.</summary>
    PhysicsConstraintHandle CreateSwingTwistConstraint(in SwingTwistConstraint3DDesc desc);
    /// <summary>Configures the angular motor drive on a single constraint.</summary>
    void SetJointDrive(PhysicsConstraintHandle constraint, in JointDrive drive);
    /// <summary>Configures angular motor drives on a batch of constraints without allocating.</summary>
    void SetJointDrives(ReadOnlySpan<PhysicsConstraintHandle> constraints, ReadOnlySpan<JointDrive> drives);
    /// <summary>Destroys constraint.</summary>
    void DestroyConstraint(PhysicsConstraintHandle handle);

    /// <summary>Attempts to dequeue contact event.</summary>
    bool TryDequeueContactEvent(out ContactEvent3D contactEvent);
    /// <summary>Discards pending contact events that have not yet been returned by <see cref="TryDequeueContactEvent"/>.</summary>
    void DrainContactEvents();
    /// <summary>Tests a ray from <paramref name="origin"/> along <paramref name="direction"/> up to <paramref name="maxDistance"/> world units; returns <see langword="true"/> when a body is hit.</summary>
    /// <param name="origin">Ray origin in world units.</param>
    /// <param name="direction">Ray direction; the backend normalizes it.</param>
    /// <param name="maxDistance">Maximum ray length in world units.</param>
    /// <param name="hit">Receives the closest hit, or the default value when no body is hit.</param>
    bool TryRaycast(Vector3 origin, Vector3 direction, float maxDistance, out RaycastHit3D hit);
    /// <summary>Tests a ray up to <paramref name="maxDistance"/> world units, applying the specified layer, sensor, and ignored-body filters.</summary>
    /// <param name="origin">Ray origin in world units.</param>
    /// <param name="direction">Ray direction; the backend normalizes it.</param>
    /// <param name="maxDistance">Maximum ray length in world units.</param>
    /// <param name="filter">Layer, sensor, and body-exclusion settings.</param>
    /// <param name="hit">Receives the closest matching hit, or the default value when no body is hit.</param>
    bool TryRaycast(Vector3 origin, Vector3 direction, float maxDistance, in RaycastFilter3D filter, out RaycastHit3D hit);
    /// <summary>Advances the physics simulation by the supplied time step in seconds.</summary>
    void Step(float deltaTimeSeconds);
    /// <summary>
    /// Shifts all active bodies and character controllers by <paramref name="localShiftDelta"/> without waking sleeping bodies or altering velocities.
    /// </summary>
    void ShiftOrigin(Vector3 localShiftDelta);
}
