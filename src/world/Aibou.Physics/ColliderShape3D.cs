using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Describes a primitive 3D collision shape (box, sphere, or capsule).
/// </summary>
public readonly struct ColliderShape3D
{
    /// <summary>Specifies kind values.</summary>
    public enum Kind : byte
    {
        /// <summary>Axis-aligned box shape.</summary>
        Box = 0,
        /// <summary>Spherical shape.</summary>
        Sphere = 1,
        /// <summary>Capsule shape.</summary>
        Capsule = 2
    }

    /// <summary>The shape kind.</summary>
    public readonly Kind ShapeKind;
    /// <summary>The half extents.</summary>
    public readonly Vector3 HalfExtents;
    /// <summary>The radius.</summary>
    public readonly float Radius;
    /// <summary>The half height.</summary>
    public readonly float HalfHeight;

    private ColliderShape3D(Kind kind, Vector3 halfExtents, float radius, float halfHeight)
    {
        ShapeKind = kind;
        HalfExtents = halfExtents;
        Radius = radius;
        HalfHeight = halfHeight;
    }

    /// <summary>Creates a box collider shape from the supplied dimensions.</summary>
    public static ColliderShape3D Box(Vector3 halfExtents) => new(Kind.Box, halfExtents, 0f, 0f);
    /// <summary>Creates a spherical collider shape with the supplied radius.</summary>
    public static ColliderShape3D Sphere(float radius) => new(Kind.Sphere, default, radius, 0f);
    /// <summary>Creates a capsule collider shape from the supplied dimensions.</summary>
    public static ColliderShape3D Capsule(float radius, float halfHeight) => new(Kind.Capsule, default, radius, halfHeight);
}
