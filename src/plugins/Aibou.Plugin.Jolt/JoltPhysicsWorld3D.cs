using System.Collections.Concurrent;
using System.Numerics;
using Aibou.Core.Memory;
using Aibou.Physics;
using JoltPhysicsSharp;

namespace Aibou.Plugin.Jolt;

/// <summary>
/// Implements <see cref="IPhysicsWorld3D"/> backed by Jolt Physics (<c>JoltPhysicsSharp</c>), supporting awake-only transform sync, impulses/forces, sensor/contact events, and constraints.
/// </summary>
public sealed class JoltPhysicsWorld3D : IPhysicsWorld3D
{
    private static readonly ObjectLayer NonMovingLayer = 0;
    private static readonly ObjectLayer MovingLayer = 1;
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
    private readonly ConcurrentDictionary<uint, PhysicsBodyHandle> _bodyIdToHandle = new();
    private readonly Dictionary<ulong, Constraint> _constraints = new();
    private readonly List<Shape> _shapes = [];
    private readonly FixedRingQueue<ContactEvent3D> _contactEvents = new(4096);

    private ulong _nextHandle = 1;
    private ulong _nextConstraintHandle = 1;
    private bool _disposed;

    public int BodyCount => _bodies.Count;
    public int ActiveBodyCount => (int)_physicsSystem.GetNumActiveBodies(BodyType.Rigid);
    public int ConstraintCount => _constraints.Count;

    public Vector3 Gravity
    {
        get => _physicsSystem.Gravity;
        set => _physicsSystem.Gravity = value;
    }

    public JoltPhysicsWorld3D(Vector3? gravity = null)
    {
        lock (_foundationGate)
        {
            if (_foundationRefCount++ == 0)
            {
                if (!Foundation.Init(false))
                    throw new InvalidOperationException("Failed to initialize Jolt Physics foundation.");
            }
        }

        _objectLayerPairFilter = new ObjectLayerPairFilterTable(2);
        _objectLayerPairFilter.EnableCollision(NonMovingLayer, MovingLayer);
        _objectLayerPairFilter.EnableCollision(MovingLayer, MovingLayer);

        _broadPhaseLayerInterface = new BroadPhaseLayerInterfaceTable(2, 2);
        _broadPhaseLayerInterface.MapObjectToBroadPhaseLayer(NonMovingLayer, BpNonMoving);
        _broadPhaseLayerInterface.MapObjectToBroadPhaseLayer(MovingLayer, BpMoving);

        _objectVsBroadPhaseFilter = new ObjectVsBroadPhaseLayerFilterTable(
            _broadPhaseLayerInterface, 2, _objectLayerPairFilter, 2);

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
        _physicsSystem.OnContactAdded += HandleContactAdded;
        _physicsSystem.OnContactRemoved += HandleContactRemoved;

        _jobSystem = new JobSystemThreadPool(new JobSystemThreadPoolConfig
        {
            maxJobs = 2048,
            maxBarriers = 8,
            numThreads = -1
        });
        _tempAllocator = TempAllocator.CreateDefault();
    }

    public PhysicsBodyHandle CreateBody(in RigidBody3DDesc desc)
    {
        Shape shape = desc.Shape.ShapeKind switch
        {
            ColliderShape3D.Kind.Sphere => new SphereShape(desc.Shape.Radius),
            ColliderShape3D.Kind.Capsule => new CapsuleShape(desc.Shape.HalfHeight, desc.Shape.Radius),
            _ => new BoxShape(desc.Shape.HalfExtents)
        };
        _shapes.Add(shape);

        MotionType motion = desc.MotionType switch
        {
            BodyMotionType.Static => MotionType.Static,
            BodyMotionType.Kinematic => MotionType.Kinematic,
            _ => MotionType.Dynamic
        };

        ObjectLayer layer = desc.MotionType == BodyMotionType.Static ? NonMovingLayer : MovingLayer;
        Activation activation = desc.MotionType == BodyMotionType.Static ? Activation.DontActivate : Activation.Activate;

        using var creation = new BodyCreationSettings(shape, desc.Position, desc.Rotation, motion, layer)
        {
            Restitution = desc.Restitution,
            Friction = desc.Friction,
            IsSensor = desc.IsSensor
        };

        Body body = _physicsSystem.BodyInterface.CreateBody(creation);
        _physicsSystem.BodyInterface.AddBody(body, activation);

        ulong id = _nextHandle++;
        var handle = new PhysicsBodyHandle(id);
        _bodies[id] = body;
        _bodyIdToHandle[body.ID.ID] = handle;
        return handle;
    }

    public void DestroyBody(PhysicsBodyHandle handle)
    {
        if (_bodies.Remove(handle.Value, out var body))
        {
            _bodyIdToHandle.TryRemove(body.ID.ID, out _);
            _physicsSystem.BodyInterface.RemoveAndDestroyBody(body.ID);
        }
    }

    public bool IsAwake(PhysicsBodyHandle handle) =>
        _bodies.TryGetValue(handle.Value, out var body) && _physicsSystem.BodyInterface.IsActive(body.ID);

    public Vector3 GetPosition(PhysicsBodyHandle handle) =>
        _physicsSystem.BodyInterface.GetPosition(_bodies[handle.Value].ID);

    public Quaternion GetRotation(PhysicsBodyHandle handle) =>
        _physicsSystem.BodyInterface.GetRotation(_bodies[handle.Value].ID);

    public Vector3 GetLinearVelocity(PhysicsBodyHandle handle) =>
        _physicsSystem.BodyInterface.GetLinearVelocity(_bodies[handle.Value].ID);

    public void SetLinearVelocity(PhysicsBodyHandle handle, Vector3 velocity) =>
        _physicsSystem.BodyInterface.SetLinearVelocity(_bodies[handle.Value].ID, velocity);

    public void AddForce(PhysicsBodyHandle handle, Vector3 force) =>
        _physicsSystem.BodyInterface.AddForce(_bodies[handle.Value].ID, force);

    public void AddImpulse(PhysicsBodyHandle handle, Vector3 impulse) =>
        _physicsSystem.BodyInterface.AddImpulse(_bodies[handle.Value].ID, impulse);

    public void AddAngularImpulse(PhysicsBodyHandle handle, Vector3 angularImpulse) =>
        _physicsSystem.BodyInterface.AddAngularImpulse(_bodies[handle.Value].ID, angularImpulse);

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
        _constraints[id] = constraint;
        return new PhysicsConstraintHandle(id);
    }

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
        _constraints[id] = constraint;
        return new PhysicsConstraintHandle(id);
    }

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
        _constraints[id] = constraint;
        return new PhysicsConstraintHandle(id);
    }

    public void DestroyConstraint(PhysicsConstraintHandle handle)
    {
        if (_constraints.Remove(handle.Value, out var constraint))
        {
            _physicsSystem.RemoveConstraint(constraint);
            constraint.Dispose();
        }
    }

    public bool TryDequeueContactEvent(out ContactEvent3D contactEvent) =>
        _contactEvents.TryDequeue(out contactEvent);

    public bool TryRaycast(Vector3 origin, Vector3 direction, float maxDistance, out RaycastHit3D hit)
    {
        Vector3 dir = Vector3.Normalize(direction) * maxDistance;
        var ray = new Ray(origin, dir);
        if (_physicsSystem.NarrowPhaseQuery.CastRay(ray, out RayCastResult result))
        {
            _bodyIdToHandle.TryGetValue(result.BodyID.ID, out var handle);
            Vector3 hitPoint = origin + dir * result.Fraction;
            hit = new RaycastHit3D(handle, hitPoint, Vector3.UnitY, result.Fraction);
            return true;
        }
        hit = default;
        return false;
    }

    public void Step(float deltaTimeSeconds)
    {
        if (deltaTimeSeconds <= 0f) return;
        _physicsSystem.Update(deltaTimeSeconds, collisionSteps: 1, _tempAllocator, _jobSystem);
    }

    private void HandleContactAdded(PhysicsSystem system, in Body body1, in Body body2, in ContactManifold manifold, ref ContactSettings settings)
    {
        _bodyIdToHandle.TryGetValue(body1.ID.ID, out var h1);
        _bodyIdToHandle.TryGetValue(body2.ID.ID, out var h2);
        var evt = new ContactEvent3D(
            h1,
            h2,
            ContactEventType.Added,
            manifold.WorldSpaceNormal,
            manifold.PenetrationDepth,
            body1.IsSensor || body2.IsSensor);
        _contactEvents.TryEnqueue(in evt);
    }

    private void HandleContactRemoved(PhysicsSystem system, ref SubShapeIDPair subShapePair)
    {
        _bodyIdToHandle.TryGetValue(subShapePair.Body1ID.ID, out var h1);
        _bodyIdToHandle.TryGetValue(subShapePair.Body2ID.ID, out var h2);
        var evt = new ContactEvent3D(h1, h2, ContactEventType.Removed, Vector3.Zero, 0f, false);
        _contactEvents.TryEnqueue(in evt);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _physicsSystem.OnContactAdded -= HandleContactAdded;
        _physicsSystem.OnContactRemoved -= HandleContactRemoved;

        foreach (var c in _constraints.Values)
        {
            _physicsSystem.RemoveConstraint(c);
            c.Dispose();
        }
        _constraints.Clear();
        _bodies.Clear();
        _bodyIdToHandle.Clear();
        _contactEvents.Clear();

        _physicsSystem.Dispose();
        _tempAllocator.Dispose();
        _jobSystem.Dispose();

        lock (_foundationGate)
        {
            if (--_foundationRefCount == 0)
            {
                Foundation.Shutdown();
            }
        }
    }
}
