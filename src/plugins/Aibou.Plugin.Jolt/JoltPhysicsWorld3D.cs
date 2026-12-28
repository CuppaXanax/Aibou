using System.Numerics;
using Aibou.Physics;
using JoltBodyDesc = Aibou.Plugin.Jolt.JoltNativeMethods.JoltBodyDesc;
using JoltBodyState = Aibou.Plugin.Jolt.JoltNativeMethods.JoltBodyState;
using JoltCharacterDesc = Aibou.Plugin.Jolt.JoltNativeMethods.JoltCharacterDesc;
using JoltClothDesc = Aibou.Plugin.Jolt.JoltNativeMethods.JoltClothDesc;
using JoltContactEvent = Aibou.Plugin.Jolt.JoltNativeMethods.JoltContactEvent;
using JoltJointDrive = Aibou.Plugin.Jolt.JoltNativeMethods.JoltJointDrive;
using JoltQuat = Aibou.Plugin.Jolt.JoltNativeMethods.JoltQuat;
using JoltRaycastHit = Aibou.Plugin.Jolt.JoltNativeMethods.JoltRaycastHit;
using JoltTransform = Aibou.Plugin.Jolt.JoltNativeMethods.JoltTransform;
using JoltVec3 = Aibou.Plugin.Jolt.JoltNativeMethods.JoltVec3;

namespace Aibou.Plugin.Jolt;

/// <summary>
/// Implements <see cref="IPhysicsWorld3D"/> using the source-built Jolt native library, including layered collision filtering, contacts, virtual characters, constraints, and batched transform reads.
/// </summary>
public sealed class JoltPhysicsWorld3D : IPhysicsWorld3D
{
    private const int LogicalLayerCount = 16;
    private const int InitialScratchCapacity = 16;
    private const int DistanceConstraintValueCount = 8;
    private const int HingeConstraintValueCount = 9;
    private const int PointConstraintValueCount = 3;
    private const int SwingTwistConstraintValueCount = 10;

    private readonly HashSet<ulong> _bodyHandles = new();
    private readonly HashSet<ulong> _characterHandles = new();
    private readonly Dictionary<ulong, (ulong BodyA, ulong BodyB)> _constraints = new();
    private readonly List<ulong> _scratchConstraintHandles = new(8);
    private readonly Dictionary<ulong, JoltTransform> _activeTransformsByHandle = new(16);
    private ulong[] _bodyHandleScratch = new ulong[InitialScratchCapacity];
    private JoltBodyState[] _bodyStateScratch = new JoltBodyState[InitialScratchCapacity];
    private JoltTransform[] _transformScratch = new JoltTransform[InitialScratchCapacity];
    private nint _world;
    private bool _firstBodyCreated;
    private bool _disposed;

    /// <summary>Gets the lifetime number of contact notifications dropped because the consumer fell behind.</summary>
    public long DroppedContactCount => unchecked((long)JoltNativeMethods.WorldGetDroppedContactCount(_world));

    /// <summary>Gets the body count.</summary>
    public int BodyCount => (int)JoltNativeMethods.WorldGetBodyCount(_world);
    /// <summary>Gets the active body count.</summary>
    public int ActiveBodyCount => (int)JoltNativeMethods.WorldGetActiveBodyCount(_world);
    /// <summary>Gets the active soft body count.</summary>
    public int ActiveSoftBodyCount => (int)JoltNativeMethods.WorldGetActiveSoftBodyCount(_world);
    /// <summary>Gets the constraint count.</summary>
    public int ConstraintCount => (int)JoltNativeMethods.WorldGetConstraintCount(_world);

    /// <summary>The gravity.</summary>
    public Vector3 Gravity
    {
        get => FromNative(JoltNativeMethods.WorldGetGravity(_world));
        set => JoltNativeMethods.WorldSetGravity(_world, ToNative(value));
    }

    /// <summary>Initializes a new instance of <see cref="JoltPhysicsWorld3D"/>.</summary>
    public unsafe JoltPhysicsWorld3D(Vector3? gravity = null)
    {
        JoltVec3 nativeGravity = ToNative(gravity ?? new Vector3(0f, -9.81f, 0f));
        _world = JoltNativeMethods.WorldCreate(&nativeGravity);
        if (_world == nint.Zero)
        {
            throw new InvalidOperationException("Failed to initialize Jolt Physics.");
        }
    }

    /// <summary>Releases the native world if deterministic disposal was omitted.</summary>
    ~JoltPhysicsWorld3D() => ReleaseNativeWorld();

    /// <summary>Sets the layer collision.</summary>
    public void SetLayerCollision(byte layerA, byte layerB, bool enabled)
    {
        ValidateLayer(layerA, nameof(layerA));
        ValidateLayer(layerB, nameof(layerB));
        if (_firstBodyCreated)
        {
            throw new InvalidOperationException("Collision layer matrix cannot be modified after bodies have been created.");
        }

        JoltNativeMethods.WorldSetLayerCollision(_world, layerA, layerB, enabled ? (byte)1 : (byte)0);
    }

    /// <summary>Enables or disables collision filtering between the specified bodies.</summary>
    public void IgnoreCollision(PhysicsBodyHandle bodyA, PhysicsBodyHandle bodyB, bool ignore) =>
        JoltNativeMethods.WorldIgnoreCollision(_world, bodyA.Value, bodyB.Value, ignore ? (byte)1 : (byte)0);

    /// <summary>Creates body.</summary>
    public PhysicsBodyHandle CreateBody(in RigidBody3DDesc desc)
    {
        _firstBodyCreated = true;
        ValidateLayer(desc.Layer, nameof(desc));
        var nativeDesc = new JoltBodyDesc
        {
            ShapeKind = (uint)desc.Shape.ShapeKind,
            MotionType = (uint)desc.MotionType,
            HalfExtents = ToNative(desc.Shape.HalfExtents),
            Radius = desc.Shape.Radius,
            HalfHeight = desc.Shape.HalfHeight,
            Position = ToNative(desc.Position),
            Rotation = ToNative(desc.Rotation),
            Restitution = desc.Restitution,
            Friction = desc.Friction,
            IsSensor = desc.IsSensor ? (byte)1 : (byte)0,
            UseCcd = desc.UseCcd ? (byte)1 : (byte)0,
            Layer = desc.Layer,
            UserData = desc.UserData,
            GravityFactor = desc.GravityFactor,
            Mass = desc.Mass
        };

        unsafe
        {
            ulong handle = JoltNativeMethods.WorldCreateBody(_world, &nativeDesc);
            return RegisterBody(handle);
        }
    }

    /// <summary>Creates triangle mesh body.</summary>
    public unsafe PhysicsBodyHandle CreateTriangleMeshBody(
        ReadOnlySpan<Vector3> vertices,
        ReadOnlySpan<uint> indices,
        Vector3 position,
        Quaternion rotation,
        float friction = 0.5f,
        float restitution = 0.1f,
        byte layer = 0,
        ulong userData = 0)
    {
        _firstBodyCreated = true;
        ValidateLayer(layer, nameof(layer));
        var nativeVertices = new JoltVec3[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            nativeVertices[i] = ToNative(vertices[i]);
        }

        int triangleIndexCount = indices.Length - indices.Length % 3;
        fixed (JoltVec3* verticesPointer = nativeVertices)
        fixed (uint* indicesPointer = indices)
        {
            ulong handle = JoltNativeMethods.WorldCreateTriangleMeshBody(
                _world,
                verticesPointer,
                (nuint)nativeVertices.Length,
                indicesPointer,
                (nuint)triangleIndexCount,
                ToNative(position),
                ToNative(rotation),
                friction,
                restitution,
                layer,
                userData);
            return RegisterBody(handle);
        }
    }

    /// <summary>Creates convex hull body.</summary>
    public unsafe PhysicsBodyHandle CreateConvexHullBody(
        ReadOnlySpan<Vector3> points,
        BodyMotionType motionType,
        Vector3 position,
        Quaternion rotation,
        float friction = 0.5f,
        float restitution = 0.1f,
        byte layer = 0,
        ulong userData = 0)
    {
        _firstBodyCreated = true;
        ValidateLayer(layer, nameof(layer));
        var nativePoints = new JoltVec3[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            nativePoints[i] = ToNative(points[i]);
        }

        fixed (JoltVec3* pointsPointer = nativePoints)
        {
            ulong handle = JoltNativeMethods.WorldCreateConvexHullBody(
                _world,
                pointsPointer,
                (nuint)nativePoints.Length,
                (uint)motionType,
                ToNative(position),
                ToNative(rotation),
                friction,
                restitution,
                layer,
                userData);
            return RegisterBody(handle);
        }
    }

    /// <summary>Creates soft body cloth.</summary>
    public unsafe PhysicsBodyHandle CreateSoftBodyCloth(in SoftBodyCloth3DDesc desc)
    {
        _firstBodyCreated = true;
        var nativeDesc = new JoltClothDesc
        {
            Position = ToNative(desc.Position),
            GridWidth = desc.GridWidth,
            GridHeight = desc.GridHeight,
            Spacing = desc.Spacing,
            PinTopCorners = desc.PinTopCorners ? (byte)1 : (byte)0,
            Compliance = desc.Compliance,
            SolverIterations = desc.SolverIterations,
            Friction = desc.Friction,
            Restitution = desc.Restitution
        };
        ulong handle = JoltNativeMethods.WorldCreateCloth(_world, &nativeDesc);
        return RegisterBody(handle);
    }

    /// <summary>Destroys body.</summary>
    public void DestroyBody(PhysicsBodyHandle handle)
    {
        if (!_bodyHandles.Remove(handle.Value))
        {
            return;
        }

        _scratchConstraintHandles.Clear();
        foreach (var constraint in _constraints)
        {
            if (constraint.Value.BodyA == handle.Value || constraint.Value.BodyB == handle.Value)
            {
                _scratchConstraintHandles.Add(constraint.Key);
            }
        }

        for (int i = 0; i < _scratchConstraintHandles.Count; i++)
        {
            DestroyConstraint(new PhysicsConstraintHandle(_scratchConstraintHandles[i]));
        }

        JoltNativeMethods.WorldDestroyBody(_world, handle.Value);
    }

    /// <summary>Determines whether this instance is awake.</summary>
    public bool IsAwake(PhysicsBodyHandle handle) =>
        _bodyHandles.Contains(handle.Value) && JoltNativeMethods.WorldIsAwake(_world, handle.Value) != 0;

    /// <summary>Gets the position.</summary>
    public Vector3 GetPosition(PhysicsBodyHandle handle)
    {
        RequireBody(handle);
        return FromNative(JoltNativeMethods.WorldGetPosition(_world, handle.Value));
    }

    /// <summary>Gets the rotation.</summary>
    public Quaternion GetRotation(PhysicsBodyHandle handle)
    {
        RequireBody(handle);
        return FromNative(JoltNativeMethods.WorldGetRotation(_world, handle.Value));
    }

    /// <summary>Sets the position and rotation.</summary>
    public void SetPositionAndRotation(PhysicsBodyHandle handle, Vector3 position, Quaternion rotation)
    {
        if (_bodyHandles.Contains(handle.Value))
        {
            JoltNativeMethods.WorldSetPositionRotation(_world, handle.Value, ToNative(position), ToNative(rotation));
        }
    }

    /// <inheritdoc />
    public void ShiftOrigin(Vector3 localShiftDelta) =>
        JoltNativeMethods.WorldShiftOrigin(_world, ToNative(localShiftDelta));

    /// <summary>Gets the linear velocity.</summary>
    public Vector3 GetLinearVelocity(PhysicsBodyHandle handle)
    {
        RequireBody(handle);
        return FromNative(JoltNativeMethods.WorldGetLinearVelocity(_world, handle.Value));
    }

    /// <summary>Sets the linear velocity.</summary>
    public void SetLinearVelocity(PhysicsBodyHandle handle, Vector3 velocity)
    {
        if (_bodyHandles.Contains(handle.Value))
        {
            JoltNativeMethods.WorldSetLinearVelocity(_world, handle.Value, ToNative(velocity));
        }
    }

    /// <summary>Gets the angular velocity.</summary>
    public Vector3 GetAngularVelocity(PhysicsBodyHandle handle)
    {
        RequireBody(handle);
        return FromNative(JoltNativeMethods.WorldGetAngularVelocity(_world, handle.Value));
    }

    /// <summary>Sets the angular velocity.</summary>
    public void SetAngularVelocity(PhysicsBodyHandle handle, Vector3 angularVelocity)
    {
        if (_bodyHandles.Contains(handle.Value))
        {
            JoltNativeMethods.WorldSetAngularVelocity(_world, handle.Value, ToNative(angularVelocity));
        }
    }

    /// <summary>Moves the kinematic body toward the target pose during the next physics step.</summary>
    public void MoveKinematic(PhysicsBodyHandle handle, Vector3 targetPosition, Quaternion targetRotation, float deltaTimeSeconds)
    {
        if (deltaTimeSeconds > 0f && _bodyHandles.Contains(handle.Value))
        {
            JoltNativeMethods.WorldMoveKinematic(_world, handle.Value, ToNative(targetPosition), ToNative(targetRotation), deltaTimeSeconds);
        }
    }

    /// <summary>Sets the gravity factor.</summary>
    public void SetGravityFactor(PhysicsBodyHandle handle, float gravityFactor)
    {
        if (_bodyHandles.Contains(handle.Value))
        {
            JoltNativeMethods.WorldSetGravityFactor(_world, handle.Value, gravityFactor);
        }
    }

    /// <summary>Wakes the body so it participates in simulation.</summary>
    public void ActivateBody(PhysicsBodyHandle handle)
    {
        if (_bodyHandles.Contains(handle.Value))
        {
            JoltNativeMethods.WorldActivateBody(_world, handle.Value);
        }
    }

    /// <summary>Deactivates (puts to sleep) the specified body.</summary>
    public void DeactivateBody(PhysicsBodyHandle handle)
    {
        if (_bodyHandles.Contains(handle.Value))
        {
            JoltNativeMethods.WorldDeactivateBody(_world, handle.Value);
        }
    }

    /// <summary>Reads the position, rotation, velocities, and sleep state of a batch of bodies without allocating.</summary>
    public unsafe void ReadBodyStates(ReadOnlySpan<PhysicsBodyHandle> bodies, Span<BodyState> states)
    {
        if (states.Length < bodies.Length)
        {
            throw new ArgumentException("Destination states span must be at least as long as bodies span.", nameof(states));
        }
        if (bodies.IsEmpty)
        {
            return;
        }

        EnsureBodyBufferCapacity(bodies.Length);
        for (int i = 0; i < bodies.Length; i++)
        {
            _bodyHandleScratch[i] = bodies[i].Value;
        }

        fixed (ulong* handlesPointer = _bodyHandleScratch)
        fixed (JoltBodyState* statesPointer = _bodyStateScratch)
        {
            JoltNativeMethods.WorldReadBodyStates(_world, handlesPointer, (nuint)bodies.Length, statesPointer);
        }

        for (int i = 0; i < bodies.Length; i++)
        {
            ref JoltBodyState state = ref _bodyStateScratch[i];
            states[i] = new BodyState(
                FromNative(state.Position),
                FromNative(state.Rotation),
                FromNative(state.LinearVelocity),
                FromNative(state.AngularVelocity),
                state.Awake != 0);
        }
    }

    /// <summary>Writes the position, rotation, velocities, and sleep state of a batch of bodies without allocating.</summary>
    public unsafe void WriteBodyStates(ReadOnlySpan<PhysicsBodyHandle> bodies, ReadOnlySpan<BodyState> states)
    {
        if (states.Length < bodies.Length)
        {
            throw new ArgumentException("Source states span must be at least as long as bodies span.", nameof(states));
        }
        if (bodies.IsEmpty)
        {
            return;
        }

        EnsureBodyBufferCapacity(bodies.Length);
        for (int i = 0; i < bodies.Length; i++)
        {
            _bodyHandleScratch[i] = bodies[i].Value;
            ref readonly BodyState state = ref states[i];
            _bodyStateScratch[i] = new JoltBodyState
            {
                Position = ToNative(state.Position),
                Rotation = ToNative(state.Rotation),
                LinearVelocity = ToNative(state.LinearVelocity),
                AngularVelocity = ToNative(state.AngularVelocity),
                Awake = state.Awake ? (byte)1 : (byte)0
            };
        }

        fixed (ulong* handlesPointer = _bodyHandleScratch)
        fixed (JoltBodyState* statesPointer = _bodyStateScratch)
        {
            JoltNativeMethods.WorldWriteBodyStates(_world, handlesPointer, (nuint)bodies.Length, statesPointer);
        }
    }

    void IPhysicsWorld3D.ReadDynamicBodyTransforms(
        ReadOnlySpan<PhysicsBodyHandle> bodies,
        Span<PhysicsBodyTransform3D> transforms) =>
        ReadDynamicBodyTransformsCore(bodies, transforms);

    private unsafe void ReadDynamicBodyTransformsCore(
        ReadOnlySpan<PhysicsBodyHandle> bodies,
        Span<PhysicsBodyTransform3D> transforms)
    {
        if (transforms.Length < bodies.Length)
        {
            throw new ArgumentException("Destination transforms span must be at least as long as bodies span.", nameof(transforms));
        }
        if (bodies.IsEmpty)
        {
            return;
        }

        EnsureTransformCapacity(_bodyHandles.Count);
        nuint nativeCount;
        fixed (JoltTransform* transformsPointer = _transformScratch)
        {
            nativeCount = JoltNativeMethods.WorldReadDynamicTransforms(_world, transformsPointer, (nuint)_transformScratch.Length);
        }

        int count = checked((int)nativeCount);
        _activeTransformsByHandle.Clear();
        _activeTransformsByHandle.EnsureCapacity(count);
        for (int i = 0; i < count; i++)
        {
            _activeTransformsByHandle[_transformScratch[i].Handle] = _transformScratch[i];
        }

        for (int i = 0; i < bodies.Length; i++)
        {
            if (_activeTransformsByHandle.TryGetValue(bodies[i].Value, out JoltTransform transform))
            {
                transforms[i] = new PhysicsBodyTransform3D(
                    FromNative(transform.Position),
                    FromNative(transform.Rotation),
                    true);
            }
            else
            {
                transforms[i] = default;
            }
        }
    }

    /// <summary>Gets the user data.</summary>
    public ulong GetUserData(PhysicsBodyHandle handle) =>
        JoltNativeMethods.WorldGetUserData(_world, handle.Value);

    /// <summary>Adds force.</summary>
    public void AddForce(PhysicsBodyHandle handle, Vector3 force)
    {
        RequireBody(handle);
        JoltNativeMethods.WorldAddForce(_world, handle.Value, ToNative(force));
    }

    /// <summary>Adds impulse.</summary>
    public void AddImpulse(PhysicsBodyHandle handle, Vector3 impulse)
    {
        RequireBody(handle);
        JoltNativeMethods.WorldAddImpulse(_world, handle.Value, ToNative(impulse));
    }

    /// <summary>Adds angular impulse.</summary>
    public void AddAngularImpulse(PhysicsBodyHandle handle, Vector3 angularImpulse)
    {
        RequireBody(handle);
        JoltNativeMethods.WorldAddAngularImpulse(_world, handle.Value, ToNative(angularImpulse));
    }

    /// <summary>Creates character.</summary>
    public unsafe PhysicsCharacterHandle CreateCharacter(in Character3DDesc desc)
    {
        _firstBodyCreated = true;
        ValidateLayer(desc.Layer, nameof(desc));
        ValidateLayer(desc.InnerBodyLayer, nameof(desc));
        var nativeDesc = new JoltCharacterDesc
        {
            Radius = desc.Radius,
            HalfHeight = desc.HalfHeight,
            Position = ToNative(desc.Position),
            MaxSlopeAngle = desc.MaxSlopeAngleRadians,
            StepHeight = desc.StepHeight,
            Mass = desc.Mass,
            MaxStrength = desc.MaxStrength,
            Layer = desc.Layer,
            InnerBodyLayer = desc.InnerBodyLayer,
            Up = ToNative(desc.Up),
            UserData = desc.UserData
        };
        ulong innerBodyHandle = 0;
        ulong handle = JoltNativeMethods.WorldCreateCharacter(_world, &nativeDesc, &innerBodyHandle);
        if (handle == 0)
        {
            return PhysicsCharacterHandle.Invalid;
        }

        _characterHandles.Add(handle);
        return new PhysicsCharacterHandle(handle);
    }

    /// <summary>Updates character.</summary>
    public void UpdateCharacter(PhysicsCharacterHandle handle, float deltaTimeSeconds, Vector3 desiredVelocity)
    {
        if (deltaTimeSeconds > 0f && _characterHandles.Contains(handle.Value))
        {
            JoltNativeMethods.WorldUpdateCharacter(_world, handle.Value, deltaTimeSeconds, ToNative(desiredVelocity));
        }
    }

    /// <summary>Gets the character position.</summary>
    public Vector3 GetCharacterPosition(PhysicsCharacterHandle handle)
    {
        RequireCharacter(handle);
        return FromNative(JoltNativeMethods.WorldGetCharacterPosition(_world, handle.Value));
    }

    /// <summary>Sets the character position.</summary>
    public void SetCharacterPosition(PhysicsCharacterHandle handle, Vector3 position)
    {
        if (_characterHandles.Contains(handle.Value))
        {
            JoltNativeMethods.WorldSetCharacterPosition(_world, handle.Value, ToNative(position));
        }
    }

    /// <summary>Gets the character velocity.</summary>
    public Vector3 GetCharacterVelocity(PhysicsCharacterHandle handle)
    {
        RequireCharacter(handle);
        return FromNative(JoltNativeMethods.WorldGetCharacterVelocity(_world, handle.Value));
    }

    /// <summary>Sets the character velocity.</summary>
    public void SetCharacterVelocity(PhysicsCharacterHandle handle, Vector3 velocity)
    {
        if (_characterHandles.Contains(handle.Value))
        {
            JoltNativeMethods.WorldSetCharacterVelocity(_world, handle.Value, ToNative(velocity));
        }
    }

    /// <summary>Gets the ground state.</summary>
    public CharacterGroundState GetGroundState(PhysicsCharacterHandle handle)
    {
        RequireCharacter(handle);
        return JoltNativeMethods.WorldGetCharacterGroundState(_world, handle.Value) switch
        {
            1 => CharacterGroundState.OnGround,
            2 => CharacterGroundState.OnSteepGround,
            3 => CharacterGroundState.NotSupported,
            _ => CharacterGroundState.InAir
        };
    }

    /// <summary>Sets the character up.</summary>
    public void SetCharacterUp(PhysicsCharacterHandle handle, Vector3 up)
    {
        if (_characterHandles.Contains(handle.Value) && up.LengthSquared() > 1e-6f)
        {
            JoltNativeMethods.WorldSetCharacterUp(_world, handle.Value, ToNative(Vector3.Normalize(up)));
        }
    }

    /// <summary>Gets the character inner body.</summary>
    public PhysicsBodyHandle GetCharacterInnerBody(PhysicsCharacterHandle handle) =>
        _characterHandles.Contains(handle.Value)
            ? new PhysicsBodyHandle(JoltNativeMethods.WorldGetCharacterInnerBody(_world, handle.Value))
            : PhysicsBodyHandle.Invalid;

    /// <summary>Destroys character.</summary>
    public void DestroyCharacter(PhysicsCharacterHandle handle)
    {
        if (_characterHandles.Remove(handle.Value))
        {
            JoltNativeMethods.WorldDestroyCharacter(_world, handle.Value);
        }
    }

    /// <summary>Creates distance constraint.</summary>
    public unsafe PhysicsConstraintHandle CreateDistanceConstraint(in DistanceConstraint3DDesc desc)
    {
        Span<float> values = stackalloc float[DistanceConstraintValueCount];
        WriteVector(values, 0, desc.WorldAnchorA);
        WriteVector(values, 3, desc.WorldAnchorB);
        values[6] = desc.MinDistance;
        values[7] = desc.MaxDistance;
        return CreateConstraint(0, desc.BodyA, desc.BodyB, values);
    }

    /// <summary>Creates hinge constraint.</summary>
    public unsafe PhysicsConstraintHandle CreateHingeConstraint(in HingeConstraint3DDesc desc)
    {
        Span<float> values = stackalloc float[HingeConstraintValueCount];
        WriteVector(values, 0, desc.WorldAnchor);
        WriteVector(values, 3, desc.WorldHingeAxis);
        values[6] = desc.LimitsMinRadians;
        values[7] = desc.LimitsMaxRadians;
        values[8] = desc.MaxFrictionTorque;
        return CreateConstraint(1, desc.BodyA, desc.BodyB, values);
    }

    /// <summary>Creates point constraint.</summary>
    public unsafe PhysicsConstraintHandle CreatePointConstraint(in PointConstraint3DDesc desc)
    {
        Span<float> values = stackalloc float[PointConstraintValueCount];
        WriteVector(values, 0, desc.WorldPivot);
        return CreateConstraint(2, desc.BodyA, desc.BodyB, values);
    }

    /// <summary>Creates swing twist constraint.</summary>
    public unsafe PhysicsConstraintHandle CreateSwingTwistConstraint(in SwingTwistConstraint3DDesc desc)
    {
        Span<float> values = stackalloc float[SwingTwistConstraintValueCount];
        WriteVector(values, 0, desc.WorldPivot);
        WriteVector(values, 3, desc.WorldTwistAxis);
        values[6] = desc.NormalHalfConeAngleRadians;
        values[7] = desc.PlaneHalfConeAngleRadians;
        values[8] = desc.TwistMinAngleRadians;
        values[9] = desc.TwistMaxAngleRadians;
        return CreateConstraint(3, desc.BodyA, desc.BodyB, values);
    }

    /// <summary>Configures the angular motor drive on a single constraint.</summary>
    public unsafe void SetJointDrive(PhysicsConstraintHandle constraint, in JointDrive drive)
    {
        ValidateJointDrive(in drive);
        if (!_constraints.ContainsKey(constraint.Value))
        {
            return;
        }

        var nativeDrive = new JoltJointDrive
        {
            TargetLocal = ToNative(drive.Mode == JointDriveMode.Position ? Quaternion.Normalize(drive.TargetLocal) : Quaternion.Identity),
            Stiffness = drive.Stiffness,
            Damping = drive.Damping,
            MaxTorque = drive.MaxTorque,
            Mode = (uint)drive.Mode
        };
        JoltNativeMethods.WorldSetJointDrive(_world, constraint.Value, &nativeDrive);
    }

    /// <summary>Configures angular motor drives on a batch of constraints without allocating.</summary>
    public void SetJointDrives(ReadOnlySpan<PhysicsConstraintHandle> constraints, ReadOnlySpan<JointDrive> drives)
    {
        int count = Math.Min(constraints.Length, drives.Length);
        for (int i = 0; i < count; i++)
        {
            SetJointDrive(constraints[i], in drives[i]);
        }
    }

    /// <summary>Destroys constraint.</summary>
    public void DestroyConstraint(PhysicsConstraintHandle handle)
    {
        if (_constraints.Remove(handle.Value))
        {
            JoltNativeMethods.WorldDestroyConstraint(_world, handle.Value);
        }
    }

    /// <summary>Attempts to dequeue contact event.</summary>
    public bool TryDequeueContactEvent(out ContactEvent3D contactEvent)
    {
        if (JoltNativeMethods.WorldTryDequeueContact(_world, out JoltContactEvent nativeEvent) == 0)
        {
            contactEvent = default;
            return false;
        }

        contactEvent = new ContactEvent3D(
            new PhysicsBodyHandle(nativeEvent.BodyA),
            new PhysicsBodyHandle(nativeEvent.BodyB),
            (ContactEventType)nativeEvent.Type,
            FromNative(nativeEvent.Normal),
            nativeEvent.PenetrationDepth,
            nativeEvent.IsSensor != 0);
        return true;
    }

    /// <summary>Discards pending contact events that have not yet been returned by <see cref="TryDequeueContactEvent"/>.</summary>
    public void DrainContactEvents() => JoltNativeMethods.WorldDrainContacts(_world);

    /// <summary>Attempts to raycast.</summary>
    public bool TryRaycast(Vector3 origin, Vector3 direction, float maxDistance, out RaycastHit3D hit) =>
        TryRaycast(origin, direction, maxDistance, RaycastFilter3D.Default, out hit);

    /// <summary>Attempts to raycast.</summary>
    public bool TryRaycast(Vector3 origin, Vector3 direction, float maxDistance, in RaycastFilter3D filter, out RaycastHit3D hit)
    {
        if (JoltNativeMethods.WorldTryRaycast(
                _world,
                ToNative(origin),
                ToNative(direction),
                maxDistance,
                filter.LayerMask,
                filter.Ignore0.Value,
                filter.Ignore1.Value,
                filter.IncludeSensors ? (byte)1 : (byte)0,
                out JoltRaycastHit nativeHit) == 0)
        {
            hit = default;
            return false;
        }

        hit = new RaycastHit3D(
            new PhysicsBodyHandle(nativeHit.Body),
            FromNative(nativeHit.Point),
            FromNative(nativeHit.Normal),
            nativeHit.Fraction,
            nativeHit.UserData);
        return true;
    }

    /// <summary>Advances the physics simulation by the supplied time step in seconds.</summary>
    public void Step(float deltaTimeSeconds)
    {
        if (deltaTimeSeconds > 0f)
        {
            JoltNativeMethods.WorldStep(_world, deltaTimeSeconds);
        }
    }

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ReleaseNativeWorld();
        _bodyHandles.Clear();
        _characterHandles.Clear();
        _constraints.Clear();
        _activeTransformsByHandle.Clear();
        GC.SuppressFinalize(this);
    }

    private void ReleaseNativeWorld()
    {
        nint world = Interlocked.Exchange(ref _world, nint.Zero);
        if (world != nint.Zero)
        {
            JoltNativeMethods.WorldDestroy(world);
        }
    }

    private unsafe PhysicsConstraintHandle CreateConstraint(
        uint type,
        PhysicsBodyHandle bodyA,
        PhysicsBodyHandle bodyB,
        Span<float> values)
    {
        RequireBody(bodyA);
        RequireBody(bodyB);
        ulong handle;
        fixed (float* valuesPointer = values)
        {
            handle = JoltNativeMethods.WorldCreateConstraint(_world, type, bodyA.Value, bodyB.Value, valuesPointer);
        }

        if (handle == 0)
        {
            return PhysicsConstraintHandle.Invalid;
        }

        _constraints.Add(handle, (bodyA.Value, bodyB.Value));
        return new PhysicsConstraintHandle(handle);
    }

    private static void WriteVector(Span<float> destination, int offset, Vector3 value)
    {
        destination[offset] = value.X;
        destination[offset + 1] = value.Y;
        destination[offset + 2] = value.Z;
    }

    private void EnsureBodyBufferCapacity(int count)
    {
        if (_bodyHandleScratch.Length < count)
        {
            Array.Resize(ref _bodyHandleScratch, Math.Max(count, _bodyHandleScratch.Length * 2));
        }
        if (_bodyStateScratch.Length < count)
        {
            Array.Resize(ref _bodyStateScratch, Math.Max(count, _bodyStateScratch.Length * 2));
        }
    }

    private void EnsureTransformCapacity(int count)
    {
        if (_transformScratch.Length < count)
        {
            Array.Resize(ref _transformScratch, Math.Max(count, _transformScratch.Length * 2));
        }
    }

    private PhysicsBodyHandle RegisterBody(ulong handle)
    {
        if (handle == 0)
        {
            return PhysicsBodyHandle.Invalid;
        }

        _bodyHandles.Add(handle);
        return new PhysicsBodyHandle(handle);
    }

    private void RequireBody(PhysicsBodyHandle handle)
    {
        if (!_bodyHandles.Contains(handle.Value))
        {
            throw new KeyNotFoundException($"No body with handle {handle.Value} exists in this Jolt world.");
        }
    }

    private void RequireCharacter(PhysicsCharacterHandle handle)
    {
        if (!_characterHandles.Contains(handle.Value))
        {
            throw new KeyNotFoundException($"No character with handle {handle.Value} exists in this Jolt world.");
        }
    }

    private static void ValidateLayer(byte layer, string parameterName)
    {
        if (layer >= LogicalLayerCount)
        {
            throw new ArgumentOutOfRangeException(parameterName, $"Collision layer must be in [0, {LogicalLayerCount - 1}].");
        }
    }

    private static void ValidateJointDrive(in JointDrive drive)
    {
        if (!float.IsFinite(drive.Stiffness) || drive.Stiffness < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(drive), "JointDrive.Stiffness must be finite and non-negative.");
        }
        if (!float.IsFinite(drive.Damping) || drive.Damping < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(drive), "JointDrive.Damping must be finite and non-negative.");
        }
        if (!float.IsFinite(drive.MaxTorque) || drive.MaxTorque < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(drive), "JointDrive.MaxTorque must be finite and non-negative.");
        }
        if (drive.Mode == JointDriveMode.Position)
        {
            Quaternion target = drive.TargetLocal;
            if (!float.IsFinite(target.X) || !float.IsFinite(target.Y) || !float.IsFinite(target.Z) || !float.IsFinite(target.W))
            {
                throw new ArgumentException("JointDrive.TargetLocal must have finite components.", nameof(drive));
            }
            if (target.LengthSquared() < 1e-6f)
            {
                throw new ArgumentException("JointDrive.TargetLocal must be a non-zero quaternion.", nameof(drive));
            }
        }
    }

    private static JoltVec3 ToNative(Vector3 value) => new() { X = value.X, Y = value.Y, Z = value.Z };
    private static JoltQuat ToNative(Quaternion value) => new() { X = value.X, Y = value.Y, Z = value.Z, W = value.W };
    private static Vector3 FromNative(JoltVec3 value) => new(value.X, value.Y, value.Z);
    private static Quaternion FromNative(JoltQuat value) => new(value.X, value.Y, value.Z, value.W);
}
