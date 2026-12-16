using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Configures initial transform, shape, motion type, and material properties for a 3D rigid body.
/// </summary>
public readonly record struct RigidBody3DDesc(
    ColliderShape3D Shape,
    BodyMotionType MotionType,
    Vector3 Position,
    Quaternion Rotation,
    float Restitution = 0.1f,
    float Friction = 0.5f,
    bool IsSensor = false,
    bool UseCcd = false,
    byte Layer = 0,
    ulong UserData = 0,
    float GravityFactor = 1.0f,
    float Mass = 0.0f)
{
    /// <summary>Creates a dynamic rigid-body descriptor with a spherical collider.</summary>
    public static RigidBody3DDesc DynamicSphere(Vector3 position, float radius, float restitution = 0.2f) =>
        new(ColliderShape3D.Sphere(radius), BodyMotionType.Dynamic, position, Quaternion.Identity, restitution);

    /// <summary>Creates a dynamic rigid-body descriptor with a box collider.</summary>
    public static RigidBody3DDesc DynamicBox(Vector3 position, Vector3 halfExtents, float restitution = 0.1f, float friction = 0.6f) =>
        new(ColliderShape3D.Box(halfExtents), BodyMotionType.Dynamic, position, Quaternion.Identity, restitution, friction);

    /// <summary>Creates a static rigid-body descriptor with a box collider.</summary>
    public static RigidBody3DDesc StaticBox(Vector3 position, Vector3 halfExtents) =>
        new(ColliderShape3D.Box(halfExtents), BodyMotionType.Static, position, Quaternion.Identity);

    /// <summary>Creates a static sensor descriptor with a box collider.</summary>
    public static RigidBody3DDesc StaticSensorBox(Vector3 position, Vector3 halfExtents) =>
        new(ColliderShape3D.Box(halfExtents), BodyMotionType.Static, position, Quaternion.Identity, IsSensor: true);
}
