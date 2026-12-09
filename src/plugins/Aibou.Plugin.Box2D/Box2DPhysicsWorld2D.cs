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
    private readonly B2WorldId _worldId;
    private readonly Dictionary<ulong, B2BodyId> _bodies = new();
    private ulong _nextHandle = 1;
    private bool _disposed;

    public int BodyCount => _bodies.Count;

    public Vector2 Gravity
    {
        get
        {
            var g = b2World_GetGravity(_worldId);
            return new Vector2(g.X, g.Y);
        }
        set => b2World_SetGravity(_worldId, new B2Vec2(value.X, value.Y));
    }

    public Box2DPhysicsWorld2D(Vector2? gravity = null)
    {
        B2WorldDef def = b2DefaultWorldDef();
        Vector2 g = gravity ?? new Vector2(0f, -9.81f);
        def.gravity = new B2Vec2(g.X, g.Y);
        _worldId = b2CreateWorld(ref def);
    }

    public PhysicsBodyHandle CreateBody(in RigidBody2DDesc desc)
    {
        B2BodyDef bodyDef = b2DefaultBodyDef();
        bodyDef.type = desc.MotionType switch
        {
            BodyMotionType.Static => B2BodyType.b2_staticBody,
            BodyMotionType.Kinematic => B2BodyType.b2_kinematicBody,
            _ => B2BodyType.b2_dynamicBody
        };
        bodyDef.position = new B2Vec2(desc.Position.X, desc.Position.Y);
        bodyDef.rotation = b2MakeRot(desc.AngleRadians);

        B2BodyId bodyId = b2CreateBody(_worldId, ref bodyDef);

        B2ShapeDef shapeDef = b2DefaultShapeDef();
        shapeDef.density = desc.Density;
        shapeDef.material.friction = desc.Friction;
        shapeDef.material.restitution = desc.Restitution;

        if (desc.Shape.ShapeKind == ColliderShape2D.Kind.Circle)
        {
            var circle = new B2Circle(new B2Vec2(0f, 0f), desc.Shape.Radius);
            b2CreateCircleShape(bodyId, ref shapeDef, ref circle);
        }
        else
        {
            var box = b2MakeBox(desc.Shape.HalfExtents.X, desc.Shape.HalfExtents.Y);
            b2CreatePolygonShape(bodyId, ref shapeDef, ref box);
        }

        ulong id = _nextHandle++;
        _bodies[id] = bodyId;
        return new PhysicsBodyHandle(id);
    }

    public void DestroyBody(PhysicsBodyHandle handle)
    {
        if (_bodies.Remove(handle.Value, out var bodyId))
        {
            b2DestroyBody(bodyId);
        }
    }

    public Vector2 GetPosition(PhysicsBodyHandle handle)
    {
        var p = b2Body_GetPosition(_bodies[handle.Value]);
        return new Vector2(p.X, p.Y);
    }

    public float GetAngle(PhysicsBodyHandle handle)
    {
        var r = b2Body_GetRotation(_bodies[handle.Value]);
        return b2Rot_GetAngle(r);
    }

    public void SetLinearVelocity(PhysicsBodyHandle handle, Vector2 velocity)
    {
        b2Body_SetLinearVelocity(_bodies[handle.Value], new B2Vec2(velocity.X, velocity.Y));
    }

    public bool TryRaycast(Vector2 origin, Vector2 direction, float maxDistance, out RaycastHit2D hit)
    {
        Vector2 norm = Vector2.Normalize(direction);
        var filter = b2DefaultQueryFilter();
        var result = b2World_CastRayClosest(
            _worldId,
            new B2Vec2(origin.X, origin.Y),
            new B2Vec2(norm.X * maxDistance, norm.Y * maxDistance),
            ref filter);

        if (result.hit)
        {
            hit = new RaycastHit2D(
                PhysicsBodyHandle.Invalid,
                new Vector2(result.point.X, result.point.Y),
                new Vector2(result.normal.X, result.normal.Y),
                result.fraction);
            return true;
        }

        hit = default;
        return false;
    }

    public void Step(float deltaTimeSeconds)
    {
        if (deltaTimeSeconds <= 0f) return;
        b2World_Step(_worldId, deltaTimeSeconds, subStepCount: 4);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _bodies.Clear();
        b2DestroyWorld(_worldId);
    }
}
