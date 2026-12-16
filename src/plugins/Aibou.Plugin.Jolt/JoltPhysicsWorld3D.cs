using System.Collections.Concurrent;
using System.Numerics;
using Aibou.Core.Memory;
using Aibou.Physics;
using JoltPhysicsSharp;

namespace Aibou.Plugin.Jolt;

/// <summary>
/// Implements <see cref="IPhysicsWorld3D"/> backed by Jolt Physics (<c>JoltPhysicsSharp</c>), supporting 16-layer collision filtering, pair collision ignoring, accurate raycast normals, refcounted sensor events, virtual character controllers, constraints, and zero-allocation stepping.
/// </summary>
public sealed class JoltPhysicsWorld3D : IPhysicsWorld3D
{
    private const int LogicalLayerCount = 16;
    private const uint TotalObjectLayers = LogicalLayerCount * 2;
    private static readonly BroadPhaseLayer BpNonMoving = 0;
    private static readonly BroadPhaseLayer BpMoving = 1;
    private static int _foundationRefCount;
    private static readonly object _foundationGate = new();

    private readonly ObjectLayerPairFilterTable _objectLayerPairFilter;
    private readonly BroadPhaseLayerInterfaceTable _broadPhaseLayerInterface;
    private readonly ObjectVsBroadPhaseLayerFilterTable _objectVsBroadPhaseFilter;
    private readonly PhysicsSystem _physicsSystem;
    private readonly JobSystemThreadPool _jobSystem;
    private readonly TempAllocator _tempAllocator;

    private readonly Dictionary<ulong, Body> _bodies = new();
    private readonly Dictionary<ulong, BodyID> _innerBodyIds = new();
    private readonly ConcurrentDictionary<uint, PhysicsBodyHandle> _bodyIdToHandle = new();
    private readonly ConcurrentDictionary<uint, bool> _isSensorByBodyId = new();
    private readonly Dictionary<ulong, Shape> _shapesByBody = new();
    private readonly Dictionary<ulong, SoftBodySharedSettings> _softBodySettingsByBody = new();
    private readonly Dictionary<ulong, (Constraint Constraint, ulong BodyA, ulong BodyB)> _constraints = new();
    private readonly Dictionary<ulong, JointDrive> _jointDrives = new();
    private readonly List<ulong> _scratchConstraintIds = new(8);
    private readonly Dictionary<ulong, JoltCharacterEntry> _characters = new();
    private readonly FixedRingQueue<ContactEvent3D> _contactEvents = new(4096);
    private long _droppedContacts;

    /// <summary>Gets the lifetime number of contact notifications dropped because the consumer fell behind.</summary>
    public long DroppedContactCount => Interlocked.Read(ref _droppedContacts);

    private readonly JoltIgnoredPairSet _ignoredPairs = new();
    private readonly JoltRaycastBodyFilter _raycastBodyFilter;
    private readonly JoltRaycastObjectLayerFilter _raycastLayerFilter;
    private readonly JoltCharacterBodyFilter _characterBodyFilter;

    private readonly object _contactGate = new();
    private readonly Dictionary<ulong, (int RefCount, bool IsSensor, PhysicsBodyHandle HandleA, PhysicsBodyHandle HandleB)> _activePairs = new();
    private readonly List<ulong> _scratchPairKeys = new(16);

    private ulong _nextHandle = 1;
    private ulong _nextConstraintHandle = 1;
    private ulong _nextCharacterHandle = 1;
    private bool _firstBodyCreated;
    private bool _disposed;

    /// <summary>Gets the body count.</summary>
    public int BodyCount => _bodies.Count;
    /// <summary>Gets the active body count.</summary>
    public int ActiveBodyCount => (int)_physicsSystem.GetNumActiveBodies(BodyType.Rigid);
    /// <summary>Gets the active soft body count.</summary>
    public int ActiveSoftBodyCount => (int)_physicsSystem.GetNumActiveBodies(BodyType.Soft);
    /// <summary>Gets the constraint count.</summary>
    public int ConstraintCount => _constraints.Count;

    /// <summary>The gravity.</summary>
    public Vector3 Gravity
    {
        get => _physicsSystem.Gravity;
        set => _physicsSystem.Gravity = value;
    }

    /// <summary>Initializes a new instance of <see cref="JoltPhysicsWorld3D"/>.</summary>
    public JoltPhysicsWorld3D(Vector3? gravity = null)
    {
        lock (_foundationGate)
        {
            if (_foundationRefCount == 0 && !Foundation.Init(false))
            {
                throw new InvalidOperationException("Failed to initialize Jolt Physics foundation.");
            }

            _foundationRefCount++;
        }

        try
        {
            _raycastLayerFilter = new JoltRaycastObjectLayerFilter();
            _objectLayerPairFilter = new ObjectLayerPairFilterTable(TotalObjectLayers);
            _broadPhaseLayerInterface = new BroadPhaseLayerInterfaceTable(TotalObjectLayers, 2);

            for (byte layer = 0; layer < LogicalLayerCount; layer++)
            {
                _broadPhaseLayerInterface.MapObjectToBroadPhaseLayer(StaticObjectLayer(layer), BpNonMoving);
                _broadPhaseLayerInterface.MapObjectToBroadPhaseLayer(MovingObjectLayer(layer), BpMoving);
            }

            for (byte a = 0; a < LogicalLayerCount; a++)
            {
                for (byte b = a; b < LogicalLayerCount; b++)
                {
                    _objectLayerPairFilter.EnableCollision(MovingObjectLayer(a), StaticObjectLayer(b));
                    _objectLayerPairFilter.EnableCollision(StaticObjectLayer(a), MovingObjectLayer(b));
                    _objectLayerPairFilter.EnableCollision(MovingObjectLayer(a), MovingObjectLayer(b));
                }
            }

            _objectVsBroadPhaseFilter = new ObjectVsBroadPhaseLayerFilterTable(
                _broadPhaseLayerInterface, 2, _objectLayerPairFilter, TotalObjectLayers);

            var settings = new PhysicsSystemSettings
            {
                MaxBodies = 65536,
                MaxBodyPairs = 65536,
                MaxContactConstraints = 65536,
                NumBodyMutexes = 0,
                ObjectLayerPairFilter = _objectLayerPairFilter,
                BroadPhaseLayerInterface = _broadPhaseLayerInterface,
                ObjectVsBroadPhaseLayerFilter = _objectVsBroadPhaseFilter
            };

            _physicsSystem = new PhysicsSystem(settings);
            _physicsSystem.Gravity = gravity ?? new Vector3(0f, -9.81f, 0f);
            _physicsSystem.OnContactValidate += HandleContactValidate;
            _physicsSystem.OnContactAdded += HandleContactAdded;
            _physicsSystem.OnContactRemoved += HandleContactRemoved;

            _raycastBodyFilter = new JoltRaycastBodyFilter(_isSensorByBodyId);
            _characterBodyFilter = new JoltCharacterBodyFilter(_ignoredPairs);

            // Cap native physics worker threads on browser-wasm (0 in ST-WASM, at most 2 in MT-WASM)
            // so Jolt never starves the fixed Emscripten pthread pool.
            int threadCount = OperatingSystem.IsBrowser()
                ? (Environment.ProcessorCount > 1 ? System.Math.Clamp(Environment.ProcessorCount - 1, 1, 2) : 0)
                : -1;
            _jobSystem = new JobSystemThreadPool(new JobSystemThreadPoolConfig
            {
                maxJobs = 2048,
                maxBarriers = 8,
                numThreads = threadCount
            });
            _tempAllocator = TempAllocator.CreateDefault();
        }
        catch
        {
            _jobSystem?.Dispose();
            _characterBodyFilter?.Dispose();
            _raycastBodyFilter?.Dispose();
            _physicsSystem?.Dispose();
            _objectVsBroadPhaseFilter?.Dispose();
            _broadPhaseLayerInterface?.Dispose();
            _objectLayerPairFilter?.Dispose();
            _raycastLayerFilter?.Dispose();
            ReleaseFoundation();
            throw;
        }
    }

    private static ObjectLayer StaticObjectLayer(byte logicalLayer)
    {
        if (logicalLayer >= LogicalLayerCount)
        {
            throw new ArgumentOutOfRangeException(nameof(logicalLayer), $"Collision layer must be in [0, {LogicalLayerCount - 1}].");
        }

        return new ObjectLayer((ushort)(logicalLayer * 2));
    }

    private static ObjectLayer MovingObjectLayer(byte logicalLayer)
    {
        if (logicalLayer >= LogicalLayerCount)
        {
            throw new ArgumentOutOfRangeException(nameof(logicalLayer), $"Collision layer must be in [0, {LogicalLayerCount - 1}].");
        }

        return new ObjectLayer((ushort)(logicalLayer * 2 + 1));
    }

    /// <summary>Sets the layer collision.</summary>
    public void SetLayerCollision(byte layerA, byte layerB, bool enabled)
    {
        if (layerA >= LogicalLayerCount)
        {
            throw new ArgumentOutOfRangeException(nameof(layerA), $"Collision layer must be in [0, {LogicalLayerCount - 1}].");
        }

        if (layerB >= LogicalLayerCount)
        {
            throw new ArgumentOutOfRangeException(nameof(layerB), $"Collision layer must be in [0, {LogicalLayerCount - 1}].");
        }

        if (_firstBodyCreated)
        {
            throw new InvalidOperationException("Collision layer matrix cannot be modified after bodies have been created.");
        }

        ObjectLayer staticA = StaticObjectLayer(layerA);
        ObjectLayer movingA = MovingObjectLayer(layerA);
        ObjectLayer staticB = StaticObjectLayer(layerB);
        ObjectLayer movingB = MovingObjectLayer(layerB);

        if (enabled)
        {
            _objectLayerPairFilter.EnableCollision(movingA, staticB);
            _objectLayerPairFilter.EnableCollision(staticA, movingB);
            _objectLayerPairFilter.EnableCollision(movingA, movingB);
        }
        else
        {
            _objectLayerPairFilter.DisableCollision(movingA, staticB);
            _objectLayerPairFilter.DisableCollision(staticA, movingB);
            _objectLayerPairFilter.DisableCollision(movingA, movingB);
        }
    }

    /// <summary>Enables or disables collision filtering between the specified bodies.</summary>
    public void IgnoreCollision(PhysicsBodyHandle bodyA, PhysicsBodyHandle bodyB, bool ignore)
    {
        if (!TryGetBodyId(bodyA, out var idA) || !TryGetBodyId(bodyB, out var idB))
        {
            return;
        }

        _ignoredPairs.SetIgnored(idA.ID, idB.ID, ignore);
    }

    private bool TryGetBodyId(PhysicsBodyHandle handle, out BodyID bodyId)
    {
        if (handle.IsValid)
        {
            if (_bodies.TryGetValue(handle.Value, out var body))
            {
                bodyId = body.ID;
                return true;
            }
            if (_innerBodyIds.TryGetValue(handle.Value, out bodyId))
            {
                return true;
            }
        }
        bodyId = default;
        return false;
    }

    /// <summary>Creates body.</summary>
    public PhysicsBodyHandle CreateBody(in RigidBody3DDesc desc)
    {
        _firstBodyCreated = true;

        Shape shape = desc.Shape.ShapeKind switch
        {
            ColliderShape3D.Kind.Sphere => new SphereShape(desc.Shape.Radius),
            ColliderShape3D.Kind.Capsule => new CapsuleShape(desc.Shape.HalfHeight, desc.Shape.Radius),
            _ => new BoxShape(desc.Shape.HalfExtents)
        };

        MotionType motion = desc.MotionType switch
        {
            BodyMotionType.Static => MotionType.Static,
            BodyMotionType.Kinematic => MotionType.Kinematic,
            _ => MotionType.Dynamic
        };

        ObjectLayer layer = desc.MotionType == BodyMotionType.Static
            ? StaticObjectLayer(desc.Layer)
            : MovingObjectLayer(desc.Layer);
        Activation activation = desc.MotionType == BodyMotionType.Static ? Activation.DontActivate : Activation.Activate;

        using var creation = new BodyCreationSettings(shape, desc.Position, desc.Rotation, motion, layer)
        {
            Restitution = desc.Restitution,
            Friction = desc.Friction,
            IsSensor = desc.IsSensor,
            MotionQuality = desc.UseCcd ? MotionQuality.LinearCast : MotionQuality.Discrete,
            GravityFactor = desc.GravityFactor,
            UserData = desc.UserData
        };

        if (desc.Mass > 0f && desc.MotionType == BodyMotionType.Dynamic)
        {
            creation.OverrideMassProperties = OverrideMassProperties.CalculateInertia;
            creation.MassPropertiesOverride = new MassProperties { Mass = desc.Mass };
        }

        Body body = _physicsSystem.BodyInterface.CreateBody(creation);
        _physicsSystem.BodyInterface.AddBody(body, activation);

        ulong id = _nextHandle++;
        var handle = new PhysicsBodyHandle(id);
        _bodies[id] = body;
        _shapesByBody[id] = shape;
        _bodyIdToHandle[body.ID.ID] = handle;
        _isSensorByBodyId[body.ID.ID] = desc.IsSensor;
        return handle;
    }

    /// <summary>Creates triangle mesh body.</summary>
    public PhysicsBodyHandle CreateTriangleMeshBody(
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

        int triCount = indices.Length / 3;
        var verts = vertices.ToArray();
        var tris = new IndexedTriangle[triCount];
        for (int i = 0; i < triCount; i++)
        {
            uint i0 = indices[i * 3 + 0];
            uint i1 = indices[i * 3 + 1];
            uint i2 = indices[i * 3 + 2];
            tris[i] = new IndexedTriangle(i0, i1, i2, 0u, 0u);
        }

        using var meshSettings = new MeshShapeSettings(verts.AsSpan(), tris.AsSpan());
        Shape shape = meshSettings.Create();

        using var creation = new BodyCreationSettings(shape, position, rotation, MotionType.Static, StaticObjectLayer(layer))
        {
            Friction = friction,
            Restitution = restitution,
            UserData = userData
        };

        Body body = _physicsSystem.BodyInterface.CreateBody(creation);
        _physicsSystem.BodyInterface.AddBody(body, Activation.DontActivate);

        ulong id = _nextHandle++;
        var handle = new PhysicsBodyHandle(id);
        _bodies[id] = body;
        _shapesByBody[id] = shape;
        _bodyIdToHandle[body.ID.ID] = handle;
        _isSensorByBodyId[body.ID.ID] = false;
        return handle;
    }

    /// <summary>Creates convex hull body.</summary>
    public PhysicsBodyHandle CreateConvexHullBody(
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

        using var hullSettings = new ConvexHullShapeSettings(points, maxConvexRadius: 0.05f);
        Shape shape = hullSettings.Create();

        MotionType motion = motionType switch
        {
            BodyMotionType.Static => MotionType.Static,
            BodyMotionType.Kinematic => MotionType.Kinematic,
            _ => MotionType.Dynamic
        };
        ObjectLayer objLayer = motionType == BodyMotionType.Static
            ? StaticObjectLayer(layer)
            : MovingObjectLayer(layer);
        Activation activation = motionType == BodyMotionType.Static ? Activation.DontActivate : Activation.Activate;

        using var creation = new BodyCreationSettings(shape, position, rotation, motion, objLayer)
        {
            Friction = friction,
            Restitution = restitution,
            UserData = userData
        };

        Body body = _physicsSystem.BodyInterface.CreateBody(creation);
        _physicsSystem.BodyInterface.AddBody(body, activation);

        ulong id = _nextHandle++;
        var handle = new PhysicsBodyHandle(id);
        _bodies[id] = body;
        _shapesByBody[id] = shape;
        _bodyIdToHandle[body.ID.ID] = handle;
        _isSensorByBodyId[body.ID.ID] = false;
        return handle;
    }

    /// <summary>Creates soft body cloth.</summary>
    public PhysicsBodyHandle CreateSoftBodyCloth(in SoftBodyCloth3DDesc desc)
    {
        _firstBodyCreated = true;

        int w = System.Math.Max(2, desc.GridWidth);
        int h = System.Math.Max(2, desc.GridHeight);
        float halfW = (w - 1) * desc.Spacing * 0.5f;
        float halfH = (h - 1) * desc.Spacing * 0.5f;

        var shared = new SoftBodySharedSettings();
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                bool pinned = desc.PinTopCorners && y == 0 && (x == 0 || x == w - 1);
                var pos = new Vector3(x * desc.Spacing - halfW, 0f, y * desc.Spacing - halfH);
                var v = new SoftBodySharedSettings.Vertex(pos, Vector3.Zero, pinned ? 0f : 1f);
                shared.AddVertex(in v);
            }
        }

        for (int y = 0; y < h - 1; y++)
        {
            for (int x = 0; x < w - 1; x++)
            {
                uint i00 = (uint)(y * w + x);
                uint i10 = (uint)(y * w + x + 1);
                uint i01 = (uint)((y + 1) * w + x);
                uint i11 = (uint)((y + 1) * w + x + 1);
                var f1 = new SoftBodySharedSettings.Face(i00, i01, i11, 0u);
                var f2 = new SoftBodySharedSettings.Face(i00, i11, i10, 0u);
                shared.AddFace(in f1);
                shared.AddFace(in f2);
            }
        }

        shared.CreateConstraints(desc.Compliance, SoftBodyBendType.Distance);
        shared.Optimize();

        var posWorld = desc.Position;
        var rotWorld = Quaternion.Identity;
        using var creation = new SoftBodyCreationSettings(shared, posWorld, rotWorld, MovingObjectLayer(0))
        {
            NumIterations = desc.SolverIterations,
            Friction = desc.Friction,
            Restitution = desc.Restitution,
            FacesDoubleSided = true
        };

        Body body = _physicsSystem.BodyInterface.CreateSoftBody(creation);
        _physicsSystem.BodyInterface.AddBody(body, Activation.Activate);

        ulong id = _nextHandle++;
        var handle = new PhysicsBodyHandle(id);
        _bodies[id] = body;
        _softBodySettingsByBody[id] = shared;
        _bodyIdToHandle[body.ID.ID] = handle;
        _isSensorByBodyId[body.ID.ID] = false;
        return handle;
    }

    /// <summary>Destroys body.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Native body lifetime is managed by Jolt PhysicsSystem.BodyInterface.RemoveAndDestroyBody.")]
    public void DestroyBody(PhysicsBodyHandle handle)
    {
        if (!_bodies.Remove(handle.Value, out var body))
        {
            return;
        }

        DestroyConstraintsForBody(handle.Value);

        uint rawId = body.ID.ID;
        EmitSyntheticRemovedEventsForBody(rawId);
        _ignoredPairs.RemoveAllForBody(rawId);
        _isSensorByBodyId.TryRemove(rawId, out _);
        _bodyIdToHandle.TryRemove(rawId, out _);
        _physicsSystem.BodyInterface.RemoveAndDestroyBody(body.ID);

        if (_shapesByBody.Remove(handle.Value, out var shape))
        {
            shape.Dispose();
        }
        if (_softBodySettingsByBody.Remove(handle.Value, out var softSettings))
        {
            softSettings.Dispose();
        }
    }

    private void DestroyConstraintsForBody(ulong bodyHandle)
    {
        if (_constraints.Count == 0)
        {
            return;
        }

        _scratchConstraintIds.Clear();
        foreach (var kv in _constraints)
        {
            if (kv.Value.BodyA == bodyHandle || kv.Value.BodyB == bodyHandle)
            {
                _scratchConstraintIds.Add(kv.Key);
            }
        }

        for (int i = 0; i < _scratchConstraintIds.Count; i++)
        {
            DestroyConstraint(new PhysicsConstraintHandle(_scratchConstraintIds[i]));
        }
    }

    private void EmitSyntheticRemovedEventsForBody(uint rawBodyId)
    {
        lock (_contactGate)
        {
            if (_activePairs.Count == 0)
            {
                return;
            }

            _scratchPairKeys.Clear();
            foreach (var kv in _activePairs)
            {
                uint a = (uint)(kv.Key >> 32);
                uint b = (uint)(kv.Key & 0xFFFFFFFFu);
                if (a == rawBodyId || b == rawBodyId)
                {
                    _scratchPairKeys.Add(kv.Key);
                }
            }

            for (int i = 0; i < _scratchPairKeys.Count; i++)
            {
                ulong key = _scratchPairKeys[i];
                if (_activePairs.Remove(key, out var entry))
                {
                    var evt = new ContactEvent3D(
                        entry.HandleA,
                        entry.HandleB,
                        ContactEventType.Removed,
                        Vector3.Zero,
                        0f,
                        entry.IsSensor);
                    if (!_contactEvents.TryEnqueue(in evt))
                    {
                        Interlocked.Increment(ref _droppedContacts);
                    }
                }
            }
            _scratchPairKeys.Clear();
        }
    }

    /// <summary>Determines whether this instance is awake.</summary>
    public bool IsAwake(PhysicsBodyHandle handle) =>
        _bodies.TryGetValue(handle.Value, out var body) && _physicsSystem.BodyInterface.IsActive(body.ID);

    /// <summary>Gets the position.</summary>
    public Vector3 GetPosition(PhysicsBodyHandle handle) =>
        _physicsSystem.BodyInterface.GetPosition(_bodies[handle.Value].ID);

    /// <summary>Gets the rotation.</summary>
    public Quaternion GetRotation(PhysicsBodyHandle handle) =>
        _physicsSystem.BodyInterface.GetRotation(_bodies[handle.Value].ID);

    /// <summary>Sets the position and rotation.</summary>
    public void SetPositionAndRotation(PhysicsBodyHandle handle, Vector3 position, Quaternion rotation)
    {
        if (_bodies.TryGetValue(handle.Value, out var body))
        {
            _physicsSystem.BodyInterface.SetPositionAndRotation(body.ID, position, rotation, Activation.Activate);
        }
    }

    /// <inheritdoc />
    public void ShiftOrigin(Vector3 localShiftDelta)
    {
        if (localShiftDelta == Vector3.Zero)
        {
            return;
        }

        var bodyInterface = _physicsSystem.BodyInterface;
        foreach (var kv in _bodies)
        {
            BodyID id = kv.Value.ID;
            Vector3 pos = bodyInterface.GetPosition(id);
            bodyInterface.SetPosition(id, pos + localShiftDelta, Activation.DontActivate);
        }

        foreach (var kv in _characters)
        {
            JoltCharacterEntry entry = kv.Value;
            entry.Character.Position += localShiftDelta;
            if (entry.InnerBodyId != 0 && entry.InnerBodyId != uint.MaxValue)
            {
                var innerId = new BodyID(entry.InnerBodyId);
                Vector3 innerPos = bodyInterface.GetPosition(innerId);
                bodyInterface.SetPosition(innerId, innerPos + localShiftDelta, Activation.DontActivate);
            }
        }
    }

    /// <summary>Gets the linear velocity.</summary>
    public Vector3 GetLinearVelocity(PhysicsBodyHandle handle) =>
        _physicsSystem.BodyInterface.GetLinearVelocity(_bodies[handle.Value].ID);

    /// <summary>Sets the linear velocity.</summary>
    public void SetLinearVelocity(PhysicsBodyHandle handle, Vector3 velocity) =>
        _physicsSystem.BodyInterface.SetLinearVelocity(_bodies[handle.Value].ID, velocity);

    /// <summary>Gets the angular velocity.</summary>
    public Vector3 GetAngularVelocity(PhysicsBodyHandle handle) =>
        _physicsSystem.BodyInterface.GetAngularVelocity(_bodies[handle.Value].ID);

    /// <summary>Sets the angular velocity.</summary>
    public void SetAngularVelocity(PhysicsBodyHandle handle, Vector3 angularVelocity) =>
        _physicsSystem.BodyInterface.SetAngularVelocity(_bodies[handle.Value].ID, angularVelocity);

    /// <summary>Moves the kinematic body toward the target pose during the next physics step.</summary>
    public void MoveKinematic(PhysicsBodyHandle handle, Vector3 targetPosition, Quaternion targetRotation, float deltaTimeSeconds)
    {
        if (deltaTimeSeconds <= 0f)
        {
            return;
        }

        if (_bodies.TryGetValue(handle.Value, out var body))
        {
            _physicsSystem.BodyInterface.MoveKinematic(body.ID, targetPosition, targetRotation, deltaTimeSeconds);
        }
    }

    /// <summary>Sets the gravity factor.</summary>
    public void SetGravityFactor(PhysicsBodyHandle handle, float gravityFactor)
    {
        if (_bodies.TryGetValue(handle.Value, out var body))
        {
            _physicsSystem.BodyInterface.SetGravityFactor(body.ID, gravityFactor);
        }
    }

    /// <summary>Wakes the body so it participates in simulation.</summary>
    public void ActivateBody(PhysicsBodyHandle handle)
    {
        if (_bodies.TryGetValue(handle.Value, out var body))
        {
            _physicsSystem.BodyInterface.ActivateBody(body.ID);
        }
    }

    /// <summary>Deactivates (puts to sleep) the specified body.</summary>
    public void DeactivateBody(PhysicsBodyHandle handle)
    {
        if (_bodies.TryGetValue(handle.Value, out var body))
        {
            _physicsSystem.BodyInterface.DeactivateBody(body.ID);
        }
    }

    /// <summary>Reads the position, rotation, velocities, and sleep state of a batch of bodies without allocating.</summary>
    public void ReadBodyStates(ReadOnlySpan<PhysicsBodyHandle> bodies, Span<BodyState> states)
    {
        if (states.Length < bodies.Length)
        {
            throw new ArgumentException("Destination states span must be at least as long as bodies span.", nameof(states));
        }

        var bodyInterface = _physicsSystem.BodyInterface;
        for (int i = 0; i < bodies.Length; i++)
        {
            PhysicsBodyHandle handle = bodies[i];
            if (!handle.IsValid || !_bodies.TryGetValue(handle.Value, out var body))
            {
                states[i] = default;
                continue;
            }

            BodyID id = body.ID;
            states[i] = new BodyState(
                bodyInterface.GetPosition(id),
                bodyInterface.GetRotation(id),
                bodyInterface.GetLinearVelocity(id),
                bodyInterface.GetAngularVelocity(id),
                bodyInterface.IsActive(id));
        }
    }

    /// <summary>Writes the position, rotation, velocities, and sleep state of a batch of bodies without allocating.</summary>
    public void WriteBodyStates(ReadOnlySpan<PhysicsBodyHandle> bodies, ReadOnlySpan<BodyState> states)
    {
        if (states.Length < bodies.Length)
        {
            throw new ArgumentException("Source states span must be at least as long as bodies span.", nameof(states));
        }

        var bodyInterface = _physicsSystem.BodyInterface;
        for (int i = 0; i < bodies.Length; i++)
        {
            PhysicsBodyHandle handle = bodies[i];
            if (!handle.IsValid || !_bodies.TryGetValue(handle.Value, out var body))
            {
                continue;
            }

            ref readonly BodyState st = ref states[i];
            BodyID id = body.ID;
            Quaternion rot = st.Rotation.LengthSquared() > 1e-6f ? Quaternion.Normalize(st.Rotation) : Quaternion.Identity;
            Activation activation = st.Awake ? Activation.Activate : Activation.DontActivate;
            bodyInterface.SetPositionAndRotation(id, st.Position, rot, activation);
            bodyInterface.SetLinearVelocity(id, st.LinearVelocity);
            bodyInterface.SetAngularVelocity(id, st.AngularVelocity);
            if (!st.Awake)
            {
                bodyInterface.DeactivateBody(id);
            }
        }
    }

    /// <summary>Gets the user data.</summary>
    public ulong GetUserData(PhysicsBodyHandle handle) =>
        TryGetBodyId(handle, out var bodyId) ? _physicsSystem.BodyInterface.GetUserData(bodyId) : 0UL;

    /// <summary>Adds force.</summary>
    public void AddForce(PhysicsBodyHandle handle, Vector3 force) =>
        _physicsSystem.BodyInterface.AddForce(_bodies[handle.Value].ID, force);

    /// <summary>Adds impulse.</summary>
    public void AddImpulse(PhysicsBodyHandle handle, Vector3 impulse) =>
        _physicsSystem.BodyInterface.AddImpulse(_bodies[handle.Value].ID, impulse);

    /// <summary>Adds angular impulse.</summary>
    public void AddAngularImpulse(PhysicsBodyHandle handle, Vector3 angularImpulse) =>
        _physicsSystem.BodyInterface.AddAngularImpulse(_bodies[handle.Value].ID, angularImpulse);

    /// <summary>Creates character.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "CharacterVirtual ownership transfers to JoltCharacterEntry in _characters, which disposes it.")]
    public PhysicsCharacterHandle CreateCharacter(in Character3DDesc desc)
    {
        _firstBodyCreated = true;

        Vector3 up = desc.Up.LengthSquared() > 1e-6f ? Vector3.Normalize(desc.Up) : Vector3.UnitY;
        var standingShape = new CapsuleShape(desc.HalfHeight, desc.Radius);
        var innerBodyShape = new CapsuleShape(desc.HalfHeight, desc.Radius);
        ObjectLayer moveLayer = MovingObjectLayer(desc.Layer);
        ObjectLayer innerLayer = MovingObjectLayer(desc.InnerBodyLayer);

        var settings = new CharacterVirtualSettings
        {
            Shape = standingShape,
            InnerBodyShape = innerBodyShape,
            InnerBodyLayer = innerLayer,
            Mass = desc.Mass,
            MaxStrength = desc.MaxStrength,
            MaxSlopeAngle = desc.MaxSlopeAngleRadians,
            Up = up,
            SupportingVolume = new Plane(up, -desc.Radius)
        };

        var character = new CharacterVirtual(settings, desc.Position, Quaternion.Identity, desc.UserData, _physicsSystem);
        BodyID innerId = character.InnerBodyID;
        PhysicsBodyHandle innerHandle = PhysicsBodyHandle.Invalid;
        if (innerId.ID != 0 && innerId.ID != uint.MaxValue)
        {
            _physicsSystem.BodyInterface.SetUserData(innerId, desc.UserData);
            ulong handleVal = _nextHandle++;
            innerHandle = new PhysicsBodyHandle(handleVal);
            _innerBodyIds[handleVal] = innerId;
            _bodyIdToHandle[innerId.ID] = innerHandle;
            _isSensorByBodyId[innerId.ID] = false;
        }

        ulong charId = _nextCharacterHandle++;
        _characters[charId] = new JoltCharacterEntry(
            character,
            standingShape,
            innerBodyShape,
            desc.StepHeight,
            moveLayer,
            innerHandle,
            innerId.ID);

        return new PhysicsCharacterHandle(charId);
    }

    /// <summary>Updates character.</summary>
    public void UpdateCharacter(PhysicsCharacterHandle handle, float deltaTimeSeconds, Vector3 desiredVelocity)
    {
        if (deltaTimeSeconds <= 0f || !_characters.TryGetValue(handle.Value, out var entry))
        {
            return;
        }

        CharacterVirtual character = entry.Character;
        character.UpdateGroundVelocity();

        Vector3 up = character.Up;
        Vector3 currentVel = character.LinearVelocity;
        Vector3 groundVel = character.GroundVelocity;
        GroundState groundState = character.GroundState;

        float desiredUpSpeed = Vector3.Dot(desiredVelocity, up);
        Vector3 desiredHorizontal = desiredVelocity - up * desiredUpSpeed;

        Vector3 newVelocity;
        if (groundState == GroundState.OnGround)
        {
            newVelocity = groundVel + desiredHorizontal;
            if (desiredUpSpeed > 0f)
            {
                newVelocity += up * desiredUpSpeed;
            }
        }
        else
        {
            float currentUpSpeed = Vector3.Dot(currentVel, up);
            Vector3 verticalVel = up * currentUpSpeed + _physicsSystem.Gravity * deltaTimeSeconds;
            newVelocity = desiredHorizontal + verticalVel;
            if (groundState == GroundState.OnSteepGround)
            {
                newVelocity = character.CancelVelocityTowardsSteepSlopes(in newVelocity);
            }
        }

        character.LinearVelocity = newVelocity;

        var extSettings = new ExtendedUpdateSettings
        {
            StickToFloorStepDown = -up * System.Math.Max(0.5f, entry.StepHeight),
            WalkStairsStepUp = up * entry.StepHeight,
            WalkStairsMinStepForward = 0.02f,
            WalkStairsStepForwardTest = 0.15f,
            WalkStairsCosAngleForwardContact = MathF.Cos(75f * MathF.PI / 180f),
            WalkStairsStepDownExtra = Vector3.Zero
        };

        _characterBodyFilter.Configure(entry.InnerBodyId);
        ObjectLayer layer = entry.ObjectLayer;
        character.ExtendedUpdate(
            deltaTimeSeconds,
            extSettings,
            in layer,
            _physicsSystem,
            _tempAllocator,
            _characterBodyFilter,
            null);
    }

    /// <summary>Gets the character position.</summary>
    public Vector3 GetCharacterPosition(PhysicsCharacterHandle handle) =>
        _characters[handle.Value].Character.Position;

    /// <summary>Sets the character position.</summary>
    public void SetCharacterPosition(PhysicsCharacterHandle handle, Vector3 position)
    {
        if (_characters.TryGetValue(handle.Value, out var entry))
        {
            entry.Character.Position = position;
        }
    }

    /// <summary>Gets the character velocity.</summary>
    public Vector3 GetCharacterVelocity(PhysicsCharacterHandle handle) =>
        _characters[handle.Value].Character.LinearVelocity;

    /// <summary>Sets the character velocity.</summary>
    public void SetCharacterVelocity(PhysicsCharacterHandle handle, Vector3 velocity)
    {
        if (_characters.TryGetValue(handle.Value, out var entry))
        {
            entry.Character.LinearVelocity = velocity;
        }
    }

    /// <summary>Gets the ground state.</summary>
    public CharacterGroundState GetGroundState(PhysicsCharacterHandle handle) =>
        _characters[handle.Value].Character.GroundState switch
        {
            GroundState.OnGround => CharacterGroundState.OnGround,
            GroundState.OnSteepGround => CharacterGroundState.OnSteepGround,
            GroundState.NotSupported => CharacterGroundState.NotSupported,
            _ => CharacterGroundState.InAir
        };

    /// <summary>Sets the character up.</summary>
    public void SetCharacterUp(PhysicsCharacterHandle handle, Vector3 up)
    {
        if (_characters.TryGetValue(handle.Value, out var entry) && up.LengthSquared() > 1e-6f)
        {
            entry.Character.Up = Vector3.Normalize(up);
        }
    }

    /// <summary>Gets the character inner body.</summary>
    public PhysicsBodyHandle GetCharacterInnerBody(PhysicsCharacterHandle handle) =>
        _characters.TryGetValue(handle.Value, out var entry) ? entry.InnerBodyHandle : PhysicsBodyHandle.Invalid;

    /// <summary>Destroys character.</summary>
    public void DestroyCharacter(PhysicsCharacterHandle handle)
    {
        if (!_characters.Remove(handle.Value, out var entry))
        {
            return;
        }

        if (entry.InnerBodyId != 0 && entry.InnerBodyId != uint.MaxValue)
        {
            EmitSyntheticRemovedEventsForBody(entry.InnerBodyId);
            _ignoredPairs.RemoveAllForBody(entry.InnerBodyId);
            _isSensorByBodyId.TryRemove(entry.InnerBodyId, out _);
            _bodyIdToHandle.TryRemove(entry.InnerBodyId, out _);
            _innerBodyIds.Remove(entry.InnerBodyHandle.Value);
        }

        entry.Dispose();
    }

    /// <summary>Creates distance constraint.</summary>
    public PhysicsConstraintHandle CreateDistanceConstraint(in DistanceConstraint3DDesc desc)
    {
        var bodyA = _bodies[desc.BodyA.Value];
        var bodyB = _bodies[desc.BodyB.Value];
        var settings = new DistanceConstraintSettings
        {
            Space = ConstraintSpace.WorldSpace,
            Point1 = desc.WorldAnchorA,
            Point2 = desc.WorldAnchorB,
            MinDistance = desc.MinDistance,
            MaxDistance = desc.MaxDistance
        };
        var constraint = settings.CreateConstraint(bodyA, bodyB);
        _physicsSystem.AddConstraint(constraint);
        ulong id = _nextConstraintHandle++;
        _constraints[id] = (constraint, desc.BodyA.Value, desc.BodyB.Value);
        return new PhysicsConstraintHandle(id);
    }

    /// <summary>Creates hinge constraint.</summary>
    public PhysicsConstraintHandle CreateHingeConstraint(in HingeConstraint3DDesc desc)
    {
        var bodyA = _bodies[desc.BodyA.Value];
        var bodyB = _bodies[desc.BodyB.Value];
        Vector3 axis = Vector3.Normalize(desc.WorldHingeAxis);
        Vector3 normal = MathF.Abs(Vector3.Dot(axis, Vector3.UnitY)) < 0.9f
            ? Vector3.Normalize(Vector3.Cross(axis, Vector3.UnitY))
            : Vector3.Normalize(Vector3.Cross(axis, Vector3.UnitX));

        var settings = new HingeConstraintSettings
        {
            Space = ConstraintSpace.WorldSpace,
            Point1 = desc.WorldAnchor,
            Point2 = desc.WorldAnchor,
            HingeAxis1 = axis,
            HingeAxis2 = axis,
            NormalAxis1 = normal,
            NormalAxis2 = normal,
            LimitsMin = desc.LimitsMinRadians,
            LimitsMax = desc.LimitsMaxRadians,
            MaxFrictionTorque = desc.MaxFrictionTorque
        };
        var constraint = settings.CreateConstraint(bodyA, bodyB);
        _physicsSystem.AddConstraint(constraint);
        ulong id = _nextConstraintHandle++;
        _constraints[id] = (constraint, desc.BodyA.Value, desc.BodyB.Value);
        return new PhysicsConstraintHandle(id);
    }

    /// <summary>Creates point constraint.</summary>
    public PhysicsConstraintHandle CreatePointConstraint(in PointConstraint3DDesc desc)
    {
        var bodyA = _bodies[desc.BodyA.Value];
        var bodyB = _bodies[desc.BodyB.Value];
        var settings = new PointConstraintSettings
        {
            Space = ConstraintSpace.WorldSpace,
            Point1 = desc.WorldPivot,
            Point2 = desc.WorldPivot
        };
        var constraint = settings.CreateConstraint(bodyA, bodyB);
        _physicsSystem.AddConstraint(constraint);
        ulong id = _nextConstraintHandle++;
        _constraints[id] = (constraint, desc.BodyA.Value, desc.BodyB.Value);
        return new PhysicsConstraintHandle(id);
    }

    /// <summary>Creates swing twist constraint.</summary>
    public PhysicsConstraintHandle CreateSwingTwistConstraint(in SwingTwistConstraint3DDesc desc)
    {
        var bodyA = _bodies[desc.BodyA.Value];
        var bodyB = _bodies[desc.BodyB.Value];
        Vector3 twist = Vector3.Normalize(desc.WorldTwistAxis);
        Vector3 plane = MathF.Abs(Vector3.Dot(twist, Vector3.UnitX)) < 0.9f
            ? Vector3.Normalize(Vector3.Cross(twist, Vector3.UnitX))
            : Vector3.Normalize(Vector3.Cross(twist, Vector3.UnitY));

        var settings = new SwingTwistConstraintSettings
        {
            Space = ConstraintSpace.WorldSpace,
            Position1 = desc.WorldPivot,
            Position2 = desc.WorldPivot,
            TwistAxis1 = twist,
            TwistAxis2 = twist,
            PlaneAxis1 = plane,
            PlaneAxis2 = plane,
            NormalHalfConeAngle = desc.NormalHalfConeAngleRadians,
            PlaneHalfConeAngle = desc.PlaneHalfConeAngleRadians,
            TwistMinAngle = desc.TwistMinAngleRadians,
            TwistMaxAngle = desc.TwistMaxAngleRadians
        };
        var constraint = settings.CreateConstraint(bodyA, bodyB);
        _physicsSystem.AddConstraint(constraint);
        ulong id = _nextConstraintHandle++;
        _constraints[id] = (constraint, desc.BodyA.Value, desc.BodyB.Value);
        return new PhysicsConstraintHandle(id);
    }

    /// <summary>Configures the angular motor drive on a single constraint.</summary>
    public void SetJointDrive(PhysicsConstraintHandle constraint, in JointDrive drive)
    {
        ValidateJointDrive(in drive);

        if (!_constraints.ContainsKey(constraint.Value))
        {
            return;
        }

        if (drive.Mode == JointDriveMode.Off)
        {
            _jointDrives.Remove(constraint.Value);
            return;
        }

        Quaternion normalizedTarget = drive.Mode == JointDriveMode.Position
            ? Quaternion.Normalize(drive.TargetLocal)
            : Quaternion.Identity;

        _jointDrives[constraint.Value] = new JointDrive(
            normalizedTarget,
            drive.Stiffness,
            drive.Damping,
            drive.MaxTorque,
            drive.Mode);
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
            Quaternion q = drive.TargetLocal;
            if (!float.IsFinite(q.X) || !float.IsFinite(q.Y) || !float.IsFinite(q.Z) || !float.IsFinite(q.W))
            {
                throw new ArgumentException("JointDrive.TargetLocal must have finite components.", nameof(drive));
            }

            if (q.LengthSquared() < 1e-6f)
            {
                throw new ArgumentException("JointDrive.TargetLocal must be a non-zero quaternion.", nameof(drive));
            }
        }
    }

    /// <summary>Configures angular motor drives on a batch of constraints without allocating.</summary>
    public void SetJointDrives(ReadOnlySpan<PhysicsConstraintHandle> constraints, ReadOnlySpan<JointDrive> drives)
    {
        int count = System.Math.Min(constraints.Length, drives.Length);
        for (int i = 0; i < count; i++)
        {
            SetJointDrive(constraints[i], in drives[i]);
        }
    }

    /// <summary>Destroys constraint.</summary>
    public void DestroyConstraint(PhysicsConstraintHandle handle)
    {
        _jointDrives.Remove(handle.Value);
        if (_constraints.Remove(handle.Value, out var entry))
        {
            _physicsSystem.RemoveConstraint(entry.Constraint);
            entry.Constraint.Dispose();
        }
    }

    /// <summary>Attempts to dequeue contact event.</summary>
    public bool TryDequeueContactEvent(out ContactEvent3D contactEvent) =>
        _contactEvents.TryDequeue(out contactEvent);

    /// <summary>Discards pending contact events that have not yet been returned by <see cref="TryDequeueContactEvent"/>.</summary>
    public void DrainContactEvents() => _contactEvents.Clear();

    /// <summary>Attempts to raycast.</summary>
    public bool TryRaycast(Vector3 origin, Vector3 direction, float maxDistance, out RaycastHit3D hit) =>
        TryRaycast(origin, direction, maxDistance, RaycastFilter3D.Default, out hit);

    /// <summary>Attempts to raycast.</summary>
    public bool TryRaycast(Vector3 origin, Vector3 direction, float maxDistance, in RaycastFilter3D filter, out RaycastHit3D hit)
    {
        Vector3 dir = Vector3.Normalize(direction) * maxDistance;
        var ray = new Ray(origin, dir);

        uint ignore0 = TryGetBodyId(filter.Ignore0, out var id0) ? id0.ID : 0u;
        uint ignore1 = TryGetBodyId(filter.Ignore1, out var id1) ? id1.ID : 0u;
        _raycastBodyFilter.Configure(ignore0, ignore1, filter.IncludeSensors);
        _raycastLayerFilter.Configure(filter.LayerMask);

        if (_physicsSystem.NarrowPhaseQuery.CastRay(
                in ray,
                out RayCastResult result,
                broadPhaseFilter: null,
                objectLayerFilter: _raycastLayerFilter,
                bodyFilter: _raycastBodyFilter))
        {
            _bodyIdToHandle.TryGetValue(result.BodyID.ID, out var handle);
            Vector3 hitPoint = origin + dir * result.Fraction;
            Vector3 normal = Vector3.UnitY;
            ulong userData = 0;

            _physicsSystem.BodyLockInterface.LockRead(in result.BodyID, out BodyLockRead bodyLock);
            try
            {
                if (bodyLock.Succeeded && bodyLock.Body is { } hitBody)
                {
                    var subShapeId = new SubShapeID(result.subShapeID2);
                    normal = hitBody.GetWorldSpaceSurfaceNormal(in subShapeId, in hitPoint);
                    userData = hitBody.GetUserData();
                }
            }
            finally
            {
                _physicsSystem.BodyLockInterface.UnlockRead(in bodyLock);
            }

            hit = new RaycastHit3D(handle, hitPoint, normal, result.Fraction, userData);
            return true;
        }

        hit = default;
        return false;
    }

    /// <summary>Advances the physics simulation by the supplied time step in seconds.</summary>
    public void Step(float deltaTimeSeconds)
    {
        if (deltaTimeSeconds <= 0f)
        {
            return;
        }

        if (_jointDrives.Count > 0)
        {
            ApplyJointDrives(deltaTimeSeconds);
        }
        _physicsSystem.Update(deltaTimeSeconds, collisionSteps: 1, _tempAllocator, _jobSystem);
    }

    private void ApplyJointDrives(float deltaTimeSeconds)
    {
        const float MaxStiffnessStability = 0.45f; // kp * dt^2 < 0.5
        const float MaxDampingStability = 0.45f;   // kd * dt < 0.5

        BodyInterface bodyInterface = _physicsSystem.BodyInterface;
        float invDt = 1f / deltaTimeSeconds;
        float invDtSq = invDt * invDt;

        foreach (KeyValuePair<ulong, JointDrive> kv in _jointDrives)
        {
            JointDrive drive = kv.Value;
            if (drive.Mode == JointDriveMode.Off || drive.MaxTorque <= 0f)
            {
                continue;
            }

            if (!_constraints.TryGetValue(kv.Key, out var entry))
            {
                continue;
            }

            if (!_bodies.TryGetValue(entry.BodyA, out Body? bodyA) ||
                !_bodies.TryGetValue(entry.BodyB, out Body? bodyB))
            {
                continue;
            }

            bool dynA = bodyA.IsDynamic;
            bool dynB = bodyB.IsDynamic;
            if (!dynA && !dynB)
            {
                continue;
            }

            Quaternion rotA = bodyInterface.GetRotation(bodyA.ID);
            Quaternion rotB = bodyInterface.GetRotation(bodyB.ID);
            Vector3 angVelA = bodyInterface.GetAngularVelocity(bodyA.ID);
            Vector3 angVelB = bodyInterface.GetAngularVelocity(bodyB.ID);
            Vector3 relAngVel = angVelB - angVelA;

            Vector3 worldError = Vector3.Zero;
            if (drive.Mode == JointDriveMode.Position)
            {
                Quaternion currentLocal = Quaternion.Normalize(Quaternion.Inverse(rotA) * rotB);
                Quaternion error = drive.TargetLocal * Quaternion.Inverse(currentLocal);
                if (error.W < 0f)
                {
                    error = new Quaternion(-error.X, -error.Y, -error.Z, -error.W);
                }

                Vector3 imag = new(error.X, error.Y, error.Z);
                float sinHalf = imag.Length();
                Vector3 localAxisAngle = sinHalf > 1e-6f
                    ? imag * (2f * MathF.Atan2(sinHalf, error.W) / sinHalf)
                    : Vector3.Zero;

                worldError = Vector3.Transform(localAxisAngle, rotA);
            }

            // B10: Inertia-aware critically-damped clamped impulse.
            // Compute separate world-space effective inverse inertias along the spring error axis
            // and the relative angular velocity axis so anisotropic limbs (e.g., thin forearms where
            // bend inertia >> twist inertia) never overshoot or jitter on either axis.
            Matrix4x4 invIA = dynA ? bodyA.GetInverseInertia() : default;
            Matrix4x4 invIB = dynB ? bodyB.GetInverseInertia() : default;

            float maxKp = MaxStiffnessStability * invDtSq;
            float maxKd = MaxDampingStability * invDt;
            Vector3 angularImpulse = Vector3.Zero;

            if (drive.Mode == JointDriveMode.Position && worldError.LengthSquared() > 1e-8f)
            {
                Vector3 errDir = Vector3.Normalize(worldError);
                float invIEffSpring = 0f;
                if (dynA)
                {
                    invIEffSpring += System.Math.Max(0f, Vector3.Dot(errDir, Vector3.TransformNormal(errDir, invIA)));
                }

                if (dynB)
                {
                    invIEffSpring += System.Math.Max(0f, Vector3.Dot(errDir, Vector3.TransformNormal(errDir, invIB)));
                }

                if (invIEffSpring > 1e-9f)
                {
                    float kp = System.Math.Min(drive.Stiffness * invIEffSpring, maxKp);
                    angularImpulse += (worldError * (kp * deltaTimeSeconds)) / invIEffSpring;
                }
            }

            if (relAngVel.LengthSquared() > 1e-8f)
            {
                Vector3 velDir = Vector3.Normalize(relAngVel);
                float invIEffDamp = 0f;
                if (dynA)
                {
                    invIEffDamp += System.Math.Max(0f, Vector3.Dot(velDir, Vector3.TransformNormal(velDir, invIA)));
                }

                if (dynB)
                {
                    invIEffDamp += System.Math.Max(0f, Vector3.Dot(velDir, Vector3.TransformNormal(velDir, invIB)));
                }

                if (invIEffDamp > 1e-9f)
                {
                    float kd = System.Math.Min(drive.Damping * invIEffDamp, maxKd);
                    angularImpulse -= (relAngVel * (kd * deltaTimeSeconds)) / invIEffDamp;
                }
            }

            float maxImpulse = drive.MaxTorque * deltaTimeSeconds;
            float impSq = angularImpulse.LengthSquared();
            if (impSq > maxImpulse * maxImpulse)
            {
                angularImpulse *= maxImpulse / MathF.Sqrt(impSq);
            }

            if (impSq <= 1e-12f)
            {
                continue;
            }

            if (dynB)
            {
                bodyInterface.ActivateBody(bodyB.ID);
                bodyInterface.AddAngularImpulse(bodyB.ID, angularImpulse);
            }

            if (dynA)
            {
                bodyInterface.ActivateBody(bodyA.ID);
                bodyInterface.AddAngularImpulse(bodyA.ID, -angularImpulse);
            }
        }
    }

    private ValidateResult HandleContactValidate(
        PhysicsSystem system,
        in Body body1,
        in Body body2,
        RVector3 baseOffset,
        in CollideShapeResult collisionResult)
    {
        if (!_ignoredPairs.IsEmpty && _ignoredPairs.IsIgnored(body1.ID.ID, body2.ID.ID))
        {
            return ValidateResult.RejectAllContactsForThisBodyPair;
        }
        return ValidateResult.AcceptAllContactsForThisBodyPair;
    }

    private void HandleContactAdded(PhysicsSystem system, in Body body1, in Body body2, in ContactManifold manifold, ref ContactSettings settings)
    {
        uint id1 = body1.ID.ID;
        uint id2 = body2.ID.ID;
        ulong pairKey = JoltIgnoredPairSet.PackPair(id1, id2);
        bool isSensor = body1.IsSensor || body2.IsSensor;
        _bodyIdToHandle.TryGetValue(id1, out var h1);
        _bodyIdToHandle.TryGetValue(id2, out var h2);

        bool emitAdded = false;
        lock (_contactGate)
        {
            if (_activePairs.TryGetValue(pairKey, out var entry))
            {
                entry.RefCount++;
                _activePairs[pairKey] = entry;
            }
            else
            {
                _activePairs[pairKey] = (1, isSensor, h1, h2);
                emitAdded = true;
            }
        }

        if (emitAdded)
        {
            var evt = new ContactEvent3D(
                h1,
                h2,
                ContactEventType.Added,
                manifold.WorldSpaceNormal,
                manifold.PenetrationDepth,
                isSensor);
            if (!_contactEvents.TryEnqueue(in evt))
            {
                Interlocked.Increment(ref _droppedContacts);
            }
        }
    }

    private void HandleContactRemoved(PhysicsSystem system, ref SubShapeIDPair subShapePair)
    {
        uint id1 = subShapePair.Body1ID.ID;
        uint id2 = subShapePair.Body2ID.ID;
        ulong pairKey = JoltIgnoredPairSet.PackPair(id1, id2);

        bool emitRemoved = false;
        PhysicsBodyHandle h1 = default;
        PhysicsBodyHandle h2 = default;
        bool isSensor = false;

        lock (_contactGate)
        {
            if (_activePairs.TryGetValue(pairKey, out var entry))
            {
                entry.RefCount--;
                if (entry.RefCount <= 0)
                {
                    _activePairs.Remove(pairKey);
                    h1 = entry.HandleA;
                    h2 = entry.HandleB;
                    isSensor = entry.IsSensor;
                    emitRemoved = true;
                }
                else
                {
                    _activePairs[pairKey] = entry;
                }
            }
        }

        if (emitRemoved)
        {
            var evt = new ContactEvent3D(h1, h2, ContactEventType.Removed, Vector3.Zero, 0f, isSensor);
            if (!_contactEvents.TryEnqueue(in evt))
            {
                Interlocked.Increment(ref _droppedContacts);
            }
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

        _physicsSystem.OnContactValidate -= HandleContactValidate;
        _physicsSystem.OnContactAdded -= HandleContactAdded;
        _physicsSystem.OnContactRemoved -= HandleContactRemoved;

        foreach (var entry in _characters.Values)
        {
            entry.Dispose();
        }
        _characters.Clear();
        _innerBodyIds.Clear();

        foreach (var entry in _constraints.Values)
        {
            _physicsSystem.RemoveConstraint(entry.Constraint);
            entry.Constraint.Dispose();
        }
        _constraints.Clear();

        _bodies.Clear();
        _bodyIdToHandle.Clear();
        _isSensorByBodyId.Clear();
        _ignoredPairs.Clear();
        lock (_contactGate)
        {
            _activePairs.Clear();
        }
        _contactEvents.Clear();

        _physicsSystem.Dispose();

        foreach (var shape in _shapesByBody.Values)
        {
            shape.Dispose();
        }
        _shapesByBody.Clear();

        foreach (var sb in _softBodySettingsByBody.Values)
        {
            sb.Dispose();
        }
        _softBodySettingsByBody.Clear();

        _raycastBodyFilter.Dispose();
        _raycastLayerFilter.Dispose();
        _characterBodyFilter.Dispose();
        _objectVsBroadPhaseFilter.Dispose();
        _broadPhaseLayerInterface.Dispose();
        _objectLayerPairFilter.Dispose();
        _tempAllocator.Dispose();
        _jobSystem.Dispose();
        ReleaseFoundation();
    }

    private static void ReleaseFoundation()
    {
        lock (_foundationGate)
        {
            if (--_foundationRefCount == 0)
            {
                Foundation.Shutdown();
            }
        }
    }
}
