using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Describes a primitive 3D collision shape (box, sphere, or capsule).
/// </summary>
public readonly struct ColliderShape3D
{
    public enum Kind : byte { Box = 0, Sphere = 1, Capsule = 2 }

    public readonly Kind ShapeKind;
    public readonly Vector3 HalfExtents;
    public readonly float Radius;
    public readonly float HalfHeight;

    private ColliderShape3D(Kind kind, Vector3 halfExtents, float radius, float halfHeight)
    {
        ShapeKind = kind;
        HalfExtents = halfExtents;
        Radius = radius;
        HalfHeight = halfHeight;
    }

    public static ColliderShape3D Box(Vector3 halfExtents) => new(Kind.Box, halfExtents, 0f, 0f);
    public static ColliderShape3D Sphere(float radius) => new(Kind.Sphere, default, radius, 0f);
    public static ColliderShape3D Capsule(float radius, float halfHeight) => new(Kind.Capsule, default, radius, halfHeight);
}
