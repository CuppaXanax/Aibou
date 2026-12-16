using System.Numerics;
using Aibou.Physics;
using Box2D.NET;
using static Box2D.NET.B2Bodies;
using static Box2D.NET.B2Geometries;
using static Box2D.NET.B2MathFunction;
using static Box2D.NET.B2Shapes;
using static Box2D.NET.B2Types;
using static Box2D.NET.B2Worlds;

namespace Aibou.Plugin.Box2D;

/// <summary>
/// Implements <see cref="IPhysicsWorld2D"/> backed by Box2D v3 (<c>Box2D.NET</c>).
/// </summary>
public sealed class Box2DPhysicsWorld2D : IPhysicsWorld2D
{
    private const int InitialSlotCapacity = 1024;
    private const int EventRingCapacity = 2048;

    private readonly B2WorldId _worldId;
    private B2BodyId[] _bodyIds = new B2BodyId[InitialSlotCapacity];
    private ulong[] _userData = new ulong[InitialSlotCapacity];
    private uint[] _generations = new uint[InitialSlotCapacity];
    private bool[] _active = new bool[InitialSlotCapacity];
    private int[] _freeSlots = new int[InitialSlotCapacity];
    private int _freeCount;
    private int _bodyCount;

    private readonly ContactEvent2D[] _eventRing = new ContactEvent2D[EventRingCapacity];
    private int _eventHead;
    private int _eventTail;
    private int _eventCount;

    private bool _disposed;

    /// <summary>Gets the body count.</summary>
    public int BodyCount => _bodyCount;

    /// <summary>The gravity.</summary>
    public Vector2 Gravity
    {
        get
        {
            var g = b2World_GetGravity(_worldId);
            return new Vector2(g.X, g.Y);
        }
        set => b2World_SetGravity(_worldId, new B2Vec2(value.X, value.Y));
    }

    /// <summary>Initializes a new instance of <see cref="Box2DPhysicsWorld2D"/>.</summary>
    public Box2DPhysicsWorld2D(Vector2? gravity = null)
    {
        for (int i = 0; i < InitialSlotCapacity; i++)
        {
            _generations[i] = 1;
            _freeSlots[i] = InitialSlotCapacity - 1 - i;
        }
        _freeCount = InitialSlotCapacity;

        B2WorldDef def = b2DefaultWorldDef();
        Vector2 g = gravity ?? new Vector2(0f, -9.81f);
        def.gravity = new B2Vec2(g.X, g.Y);
        _worldId = b2CreateWorld(in def);
    }

    /// <summary>Creates body.</summary>
    public PhysicsBodyHandle CreateBody(in RigidBody2DDesc desc)
    {
        int slot = AllocateSlot();
        uint gen = _generations[slot];
        PhysicsBodyHandle handle = EncodeHandle(slot, gen);

        B2BodyDef bodyDef = b2DefaultBodyDef();
        bodyDef.type = desc.MotionType switch
        {
            BodyMotionType.Static => B2BodyType.b2_staticBody,
            BodyMotionType.Kinematic => B2BodyType.b2_kinematicBody,
            _ => B2BodyType.b2_dynamicBody
        };
        bodyDef.position = new B2Vec2(desc.Position.X, desc.Position.Y);
        bodyDef.rotation = b2MakeRot(desc.AngleRadians);
        bodyDef.gravityScale = desc.GravityScale;
        bodyDef.isBullet = desc.IsBullet;
        bodyDef.motionLocks.angularZ = desc.FixedRotation;
        bodyDef.userData = B2UserData.Unsigned(handle.Value);

        B2BodyId bodyId = b2CreateBody(_worldId, in bodyDef);

        B2ShapeDef shapeDef = b2DefaultShapeDef();
        shapeDef.density = desc.Density;
        shapeDef.material.friction = desc.Friction;
        shapeDef.material.restitution = desc.Restitution;
        shapeDef.isSensor = desc.IsSensor;
        shapeDef.enableSensorEvents = true;
        shapeDef.enableContactEvents = true;
        shapeDef.filter.categoryBits = 1UL << (desc.Layer & 63);
        shapeDef.filter.maskBits = ulong.MaxValue;

        if (desc.Shape.ShapeKind == ColliderShape2D.Kind.Circle)
        {
            var circle = new B2Circle(new B2Vec2(0f, 0f), desc.Shape.Radius);
            b2CreateCircleShape(bodyId, in shapeDef, in circle);
        }
        else if (desc.Shape.ShapeKind == ColliderShape2D.Kind.Capsule)
        {
            var capsule = new B2Capsule(
                new B2Vec2(0f, -desc.Shape.HalfHeight),
                new B2Vec2(0f, desc.Shape.HalfHeight),
                desc.Shape.Radius);
            b2CreateCapsuleShape(bodyId, in shapeDef, in capsule);
        }
        else
        {
            var box = b2MakeBox(desc.Shape.HalfExtents.X, desc.Shape.HalfExtents.Y);
            b2CreatePolygonShape(bodyId, in shapeDef, in box);
        }

        _bodyIds[slot] = bodyId;
        _userData[slot] = desc.UserData;
        _active[slot] = true;
        _bodyCount++;
        return handle;
    }

    /// <summary>Destroys body.</summary>
    public void DestroyBody(PhysicsBodyHandle handle)
    {
        if (!TryResolveSlot(handle, out int slot))
        {
            return;
        }

        B2BodyId bodyId = _bodyIds[slot];
        _active[slot] = false;
        _userData[slot] = 0;
        _bodyIds[slot] = default;
        uint nextGen = _generations[slot] + 1;
        if (nextGen == 0)
        {
            nextGen = 1;
        }

        _generations[slot] = nextGen;
        _freeSlots[_freeCount++] = slot;
        _bodyCount--;

        if (b2Body_IsValid(bodyId))
        {
            b2DestroyBody(bodyId);
        }
    }

    /// <summary>Gets the position.</summary>
    public Vector2 GetPosition(PhysicsBodyHandle handle)
    {
        int slot = ResolveSlotOrThrow(handle);
        var p = b2Body_GetPosition(_bodyIds[slot]);
        return new Vector2(p.X, p.Y);
    }

    /// <summary>Gets the angle.</summary>
    public float GetAngle(PhysicsBodyHandle handle)
    {
        int slot = ResolveSlotOrThrow(handle);
        var r = b2Body_GetRotation(_bodyIds[slot]);
        return b2Rot_GetAngle(r);
    }

    /// <summary>Sets the transform.</summary>
    public void SetTransform(PhysicsBodyHandle handle, Vector2 position, float angleRadians)
    {
        int slot = ResolveSlotOrThrow(handle);
        b2Body_SetTransform(_bodyIds[slot], new B2Vec2(position.X, position.Y), b2MakeRot(angleRadians));
    }

    /// <inheritdoc />
    public void ShiftOrigin(Vector2 localShiftDelta)
    {
        if (localShiftDelta == Vector2.Zero || _bodyCount == 0)
        {
            return;
        }

        for (int i = 0; i < _active.Length; i++)
        {
            if (!_active[i])
            {
                continue;
            }

            B2BodyId bodyId = _bodyIds[i];
            if (!b2Body_IsValid(bodyId))
            {
                continue;
            }

            bool wasAwake = b2Body_IsAwake(bodyId);
            B2Vec2 pos = b2Body_GetPosition(bodyId);
            B2Rot rot = b2Body_GetRotation(bodyId);
            b2Body_SetTransform(bodyId, new B2Vec2(pos.X + localShiftDelta.X, pos.Y + localShiftDelta.Y), rot);
            if (!wasAwake)
            {
                b2Body_SetAwake(bodyId, false);
            }
        }
    }

    /// <summary>Moves the kinematic body toward the target pose during the next physics step.</summary>
    public void MoveKinematic(PhysicsBodyHandle handle, Vector2 targetPosition, float targetAngleRadians, float deltaTimeSeconds)
    {
        if (!TryResolveSlot(handle, out int slot) || deltaTimeSeconds <= 0f)
        {
            return;
        }

        var target = new B2Transform(new B2Vec2(targetPosition.X, targetPosition.Y), b2MakeRot(targetAngleRadians));
        b2Body_SetTargetTransform(_bodyIds[slot], in target, deltaTimeSeconds, wake: true);
    }

    /// <summary>Gets the linear velocity.</summary>
    public Vector2 GetLinearVelocity(PhysicsBodyHandle handle)
    {
        int slot = ResolveSlotOrThrow(handle);
        var v = b2Body_GetLinearVelocity(_bodyIds[slot]);
        return new Vector2(v.X, v.Y);
    }

    /// <summary>Sets the linear velocity.</summary>
    public void SetLinearVelocity(PhysicsBodyHandle handle, Vector2 velocity)
    {
        int slot = ResolveSlotOrThrow(handle);
        b2Body_SetLinearVelocity(_bodyIds[slot], new B2Vec2(velocity.X, velocity.Y));
    }

    /// <summary>Applies an impulse to the specified body.</summary>
    public void ApplyImpulse(PhysicsBodyHandle handle, Vector2 impulse)
    {
        int slot = ResolveSlotOrThrow(handle);
        b2Body_ApplyLinearImpulseToCenter(_bodyIds[slot], new B2Vec2(impulse.X, impulse.Y), wake: true);
    }

    /// <summary>Gets the user data.</summary>
    public ulong GetUserData(PhysicsBodyHandle handle) =>
        TryResolveSlot(handle, out int slot) ? _userData[slot] : 0;

    /// <summary>Attempts to raycast.</summary>
    public bool TryRaycast(Vector2 origin, Vector2 direction, float maxDistance, out RaycastHit2D hit)
    {
        Vector2 norm = Vector2.Normalize(direction);
        var filter = b2DefaultQueryFilter();
        var result = b2World_CastRayClosest(
            _worldId,
            new B2Vec2(origin.X, origin.Y),
            new B2Vec2(norm.X * maxDistance, norm.Y * maxDistance),
            in filter);

        if (result.hit)
        {
            PhysicsBodyHandle hitHandle = ResolveHandleFromShape(result.shapeId);
            hit = new RaycastHit2D(
                hitHandle,
                new Vector2(result.point.X, result.point.Y),
                new Vector2(result.normal.X, result.normal.Y),
                result.fraction);
            return true;
        }

        hit = default;
        return false;
    }

    /// <summary>Attempts to dequeue contact event.</summary>
    public bool TryDequeueContactEvent(out ContactEvent2D evt)
    {
        if (_eventCount == 0)
        {
            evt = default;
            return false;
        }

        evt = _eventRing[_eventHead];
        _eventHead = (_eventHead + 1) % EventRingCapacity;
        _eventCount--;
        return true;
    }

    /// <summary>Discards pending contact events that have not yet been returned by <see cref="TryDequeueContactEvent"/>.</summary>
    public void DrainContactEvents()
    {
        _eventHead = 0;
        _eventTail = 0;
        _eventCount = 0;
    }

    /// <summary>Advances the physics simulation by the supplied time step in seconds.</summary>
    public void Step(float deltaTimeSeconds)
    {
        if (deltaTimeSeconds <= 0f)
        {
            return;
        }

        b2World_Step(_worldId, deltaTimeSeconds, subStepCount: 4);

        var sensorEvents = b2World_GetSensorEvents(_worldId);
        for (int i = 0; i < sensorEvents.beginCount; i++)
        {
            ref readonly var ev = ref sensorEvents.beginEvents[i];
            PhysicsBodyHandle bodyA = ResolveHandleFromShape(ev.sensorShapeId);
            PhysicsBodyHandle bodyB = ResolveHandleFromShape(ev.visitorShapeId);
            if (bodyA.IsValid || bodyB.IsValid)
            {
                EnqueueEvent(new ContactEvent2D(bodyA, bodyB, ContactEventType.Added, IsSensor: true));
            }
        }
        for (int i = 0; i < sensorEvents.endCount; i++)
        {
            ref readonly var ev = ref sensorEvents.endEvents[i];
            PhysicsBodyHandle bodyA = ResolveHandleFromShape(ev.sensorShapeId);
            PhysicsBodyHandle bodyB = ResolveHandleFromShape(ev.visitorShapeId);
            if (bodyA.IsValid || bodyB.IsValid)
            {
                EnqueueEvent(new ContactEvent2D(bodyA, bodyB, ContactEventType.Removed, IsSensor: true));
            }
        }

        var contactEvents = b2World_GetContactEvents(_worldId);
        for (int i = 0; i < contactEvents.beginCount; i++)
        {
            ref readonly var ev = ref contactEvents.beginEvents[i];
            PhysicsBodyHandle bodyA = ResolveHandleFromShape(ev.shapeIdA);
            PhysicsBodyHandle bodyB = ResolveHandleFromShape(ev.shapeIdB);
            if (bodyA.IsValid || bodyB.IsValid)
            {
                EnqueueEvent(new ContactEvent2D(bodyA, bodyB, ContactEventType.Added, IsSensor: false));
            }
        }
        for (int i = 0; i < contactEvents.endCount; i++)
        {
            ref readonly var ev = ref contactEvents.endEvents[i];
            PhysicsBodyHandle bodyA = ResolveHandleFromShape(ev.shapeIdA);
            PhysicsBodyHandle bodyB = ResolveHandleFromShape(ev.shapeIdB);
            if (bodyA.IsValid || bodyB.IsValid)
            {
                EnqueueEvent(new ContactEvent2D(bodyA, bodyB, ContactEventType.Removed, IsSensor: false));
            }
        }
    }

    private void EnqueueEvent(in ContactEvent2D evt)
    {
        if (_eventCount == EventRingCapacity)
        {
            _eventHead = (_eventHead + 1) % EventRingCapacity;
            _eventCount--;
        }
        _eventRing[_eventTail] = evt;
        _eventTail = (_eventTail + 1) % EventRingCapacity;
        _eventCount++;
    }

    private static PhysicsBodyHandle ResolveHandleFromShape(B2ShapeId shapeId)
    {
        if (!b2Shape_IsValid(shapeId))
        {
            return PhysicsBodyHandle.Invalid;
        }

        B2BodyId bodyId = b2Shape_GetBody(shapeId);
        if (!b2Body_IsValid(bodyId))
        {
            return PhysicsBodyHandle.Invalid;
        }

        ulong raw = b2Body_GetUserData(bodyId).GetUnsigned(0UL);
        return raw != 0 ? new PhysicsBodyHandle(raw) : PhysicsBodyHandle.Invalid;
    }

    private int AllocateSlot()
    {
        if (_freeCount == 0)
        {
            GrowSlots();
        }
        return _freeSlots[--_freeCount];
    }

    private void GrowSlots()
    {
        int oldCap = _bodyIds.Length;
        int newCap = oldCap * 2;
        Array.Resize(ref _bodyIds, newCap);
        Array.Resize(ref _userData, newCap);
        Array.Resize(ref _generations, newCap);
        Array.Resize(ref _active, newCap);
        Array.Resize(ref _freeSlots, newCap);
        for (int i = oldCap; i < newCap; i++)
        {
            _generations[i] = 1;
            _freeSlots[_freeCount++] = newCap - 1 - (i - oldCap);
        }
    }

    private static PhysicsBodyHandle EncodeHandle(int slot, uint generation) =>
        new(((ulong)generation << 32) | (uint)(slot + 1));

    private bool TryResolveSlot(PhysicsBodyHandle handle, out int slot)
    {
        if (!handle.IsValid)
        {
            slot = -1;
            return false;
        }
        int s = (int)(handle.Value & 0xFFFFFFFFUL) - 1;
        uint gen = (uint)(handle.Value >> 32);
        if ((uint)s < (uint)_active.Length && _active[s] && _generations[s] == gen)
        {
            slot = s;
            return true;
        }
        slot = -1;
        return false;
    }

    private int ResolveSlotOrThrow(PhysicsBodyHandle handle)
    {
        if (!TryResolveSlot(handle, out int slot))
        {
            throw new KeyNotFoundException($"Invalid or destroyed 2D physics body handle: {handle.Value}.");
        }

        return slot;
    }

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Array.Clear(_active);
        _bodyCount = 0;
        DrainContactEvents();
        b2DestroyWorld(_worldId);
    }
}
