using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Configures initial transform, shape, motion type, and material properties for a 2D rigid body.
/// </summary>
public readonly record struct RigidBody2DDesc(
    ColliderShape2D Shape,
    BodyMotionType MotionType,
    Vector2 Position,
    float AngleRadians = 0f,
    float Density = 1.0f,
    float Friction = 0.5f,
    float Restitution = 0.1f,
    bool IsSensor = false,
    byte Layer = 0,
    float GravityScale = 1.0f,
    bool FixedRotation = false,
    bool IsBullet = false,
    ulong UserData = 0)
{
    /// <summary>Creates a dynamic rigid-body descriptor with a circular collider.</summary>
    public static RigidBody2DDesc DynamicCircle(Vector2 position, float radius, float restitution = 0.2f) =>
        new(ColliderShape2D.Circle(radius), BodyMotionType.Dynamic, position, 0f, 1.0f, 0.5f, restitution);

    /// <summary>Creates a static rigid-body descriptor with a box collider.</summary>
    public static RigidBody2DDesc StaticBox(Vector2 position, Vector2 halfExtents) =>
        new(ColliderShape2D.Box(halfExtents), BodyMotionType.Static, position);
}
