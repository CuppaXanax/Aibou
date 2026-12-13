using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Defines a backend-agnostic 3D rigid-body physics world stepped during <see cref="Aibou.World.TickPhase.FixedPhysics"/>.
/// </summary>
public interface IPhysicsWorld3D : IDisposable
{
    /// <summary>Gets or sets the gravity.</summary>
    Vector3 Gravity { get; set; }
    /// <summary>Gets the body count.</summary>
    int BodyCount { get; }
    /// <summary>Gets the active body count.</summary>
    int ActiveBodyCount { get; }
    /// <summary>Gets the active soft body count.</summary>
    int ActiveSoftBodyCount { get; }
    /// <summary>Gets the constraint count.</summary>
    int ConstraintCount { get; }

    /// <summary>Creates body.</summary>
    PhysicsBodyHandle CreateBody(in RigidBody3DDesc desc);
    /// <summary>Creates triangle mesh body.</summary>
    PhysicsBodyHandle CreateTriangleMeshBody(ReadOnlySpan<Vector3> vertices, ReadOnlySpan<uint> indices, Vector3 position, Quaternion rotation, float friction = 0.5f, float restitution = 0.1f, byte layer = 0, ulong userData = 0);
    /// <summary>Creates convex hull body.</summary>
    PhysicsBodyHandle CreateConvexHullBody(ReadOnlySpan<Vector3> points, BodyMotionType motionType, Vector3 position, Quaternion rotation, float friction = 0.5f, float restitution = 0.1f, byte layer = 0, ulong userData = 0);
    /// <summary>Creates soft body cloth.</summary>
    PhysicsBodyHandle CreateSoftBodyCloth(in SoftBodyCloth3DDesc desc);
    /// <summary>Destroys body.</summary>
    void DestroyBody(PhysicsBodyHandle handle);
    /// <summary>Determines whether this instance is awake.</summary>
    bool IsAwake(PhysicsBodyHandle handle);
    /// <summary>Gets the position.</summary>
    Vector3 GetPosition(PhysicsBodyHandle handle);
    /// <summary>Gets the rotation.</summary>
    Quaternion GetRotation(PhysicsBodyHandle handle);
    /// <summary>Sets the position and rotation.</summary>
    void SetPositionAndRotation(PhysicsBodyHandle handle, Vector3 position, Quaternion rotation);
    /// <summary>Gets the linear velocity.</summary>
    Vector3 GetLinearVelocity(PhysicsBodyHandle handle);
    /// <summary>Sets the linear velocity.</summary>
    void SetLinearVelocity(PhysicsBodyHandle handle, Vector3 velocity);
    /// <summary>Gets the angular velocity.</summary>
    Vector3 GetAngularVelocity(PhysicsBodyHandle handle);
    /// <summary>Sets the angular velocity.</summary>
    void SetAngularVelocity(PhysicsBodyHandle handle, Vector3 angularVelocity);
    /// <summary>Performs the move kinematic operation.</summary>
    void MoveKinematic(PhysicsBodyHandle handle, Vector3 targetPosition, Quaternion targetRotation, float deltaTimeSeconds);
    /// <summary>Sets the gravity factor.</summary>
    void SetGravityFactor(PhysicsBodyHandle handle, float gravityFactor);
    /// <summary>Performs the activate body operation.</summary>
    void ActivateBody(PhysicsBodyHandle handle);
    /// <summary>Deactivates (puts to sleep) the specified body.</summary>
    void DeactivateBody(PhysicsBodyHandle handle);
    /// <summary>Reads the position, rotation, velocities, and sleep state of a batch of bodies without allocating.</summary>
    void ReadBodyStates(ReadOnlySpan<PhysicsBodyHandle> bodies, Span<BodyState> states);
    /// <summary>Writes the position, rotation, velocities, and sleep state of a batch of bodies without allocating.</summary>
    void WriteBodyStates(ReadOnlySpan<PhysicsBodyHandle> bodies, ReadOnlySpan<BodyState> states);
    /// <summary>Gets the user data.</summary>
    ulong GetUserData(PhysicsBodyHandle handle);
    /// <summary>Adds force.</summary>
    void AddForce(PhysicsBodyHandle handle, Vector3 force);
    /// <summary>Adds impulse.</summary>
    void AddImpulse(PhysicsBodyHandle handle, Vector3 impulse);
    /// <summary>Adds angular impulse.</summary>
    void AddAngularImpulse(PhysicsBodyHandle handle, Vector3 angularImpulse);

    /// <summary>Sets the layer collision.</summary>
    void SetLayerCollision(byte layerA, byte layerB, bool enabled);
    /// <summary>Performs the ignore collision operation.</summary>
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
    /// <summary>Performs the drain contact events operation.</summary>
    void DrainContactEvents();
    /// <summary>Attempts to raycast.</summary>
    bool TryRaycast(Vector3 origin, Vector3 direction, float maxDistance, out RaycastHit3D hit);
    /// <summary>Attempts to raycast.</summary>
    bool TryRaycast(Vector3 origin, Vector3 direction, float maxDistance, in RaycastFilter3D filter, out RaycastHit3D hit);
    /// <summary>Performs the step operation.</summary>
    void Step(float deltaTimeSeconds);
    /// <summary>
    /// Shifts all active bodies and character controllers by <paramref name="localShiftDelta"/> without waking sleeping bodies or altering velocities.
    /// </summary>
    void ShiftOrigin(Vector3 localShiftDelta);
}
