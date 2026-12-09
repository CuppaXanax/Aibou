using System.Numerics;
using Aibou.Physics;
using JoltPhysicsSharp;

namespace Aibou.Plugin.Jolt;

/// <summary>
/// Implements <see cref="IPhysicsWorld3D"/> backed by Jolt Physics (<c>JoltPhysicsSharp</c>).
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
    private readonly Dictionary<ulong, BodyID> _bodies = new();
    private readonly List<Shape> _shapes = [];
    private ulong _nextHandle = 1;
    private bool _disposed;

    public int BodyCount => _bodies.Count;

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
            Friction = desc.Friction
        };

        BodyID bodyId = _physicsSystem.BodyInterface.CreateAndAddBody(creation, activation);
        ulong id = _nextHandle++;
        _bodies[id] = bodyId;
        return new PhysicsBodyHandle(id);
    }

    public void DestroyBody(PhysicsBodyHandle handle)
    {
        if (_bodies.Remove(handle.Value, out var bodyId))
        {
            _physicsSystem.BodyInterface.RemoveAndDestroyBody(bodyId);
        }
    }

    public Vector3 GetPosition(PhysicsBodyHandle handle) =>
        _physicsSystem.BodyInterface.GetPosition(_bodies[handle.Value]);

    public Quaternion GetRotation(PhysicsBodyHandle handle) =>
        _physicsSystem.BodyInterface.GetRotation(_bodies[handle.Value]);

    public void SetLinearVelocity(PhysicsBodyHandle handle, Vector3 velocity) =>
        _physicsSystem.BodyInterface.SetLinearVelocity(_bodies[handle.Value], velocity);

    public bool TryRaycast(Vector3 origin, Vector3 direction, float maxDistance, out RaycastHit3D hit)
    {
        Vector3 dir = Vector3.Normalize(direction) * maxDistance;
        var ray = new Ray(origin, dir);
        if (_physicsSystem.NarrowPhaseQuery.CastRay(ray, out RayCastResult result))
        {
            Vector3 hitPoint = origin + dir * result.Fraction;
            hit = new RaycastHit3D(PhysicsBodyHandle.Invalid, hitPoint, Vector3.UnitY, result.Fraction);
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

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _bodies.Clear();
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
