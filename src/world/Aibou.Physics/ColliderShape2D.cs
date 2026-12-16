using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Describes a primitive 2D collision shape (box, circle, or capsule).
/// </summary>
public readonly struct ColliderShape2D
{
    /// <summary>Specifies kind values.</summary>
    public enum Kind : byte
    {
        /// <summary>Axis-aligned box shape.</summary>
        Box = 0,
        /// <summary>Circular shape.</summary>
        Circle = 1,
        /// <summary>Capsule shape.</summary>
        Capsule = 2
    }

    /// <summary>The shape kind.</summary>
    public readonly Kind ShapeKind;
    /// <summary>The half extents.</summary>
    public readonly Vector2 HalfExtents;
    /// <summary>The radius.</summary>
    public readonly float Radius;
    /// <summary>The half height.</summary>
    public readonly float HalfHeight;

    private ColliderShape2D(Kind kind, Vector2 halfExtents, float radius, float halfHeight)
    {
        ShapeKind = kind;
        HalfExtents = halfExtents;
        Radius = radius;
        HalfHeight = halfHeight;
    }

    /// <summary>Creates a box collider shape from the supplied dimensions.</summary>
    public static ColliderShape2D Box(Vector2 halfExtents) => new(Kind.Box, halfExtents, 0f, 0f);
    /// <summary>Creates a circular collider shape with the supplied radius.</summary>
    public static ColliderShape2D Circle(float radius) => new(Kind.Circle, default, radius, 0f);
    /// <summary>Creates a capsule collider shape from the supplied dimensions.</summary>
    public static ColliderShape2D Capsule(float halfHeight, float radius) => new(Kind.Capsule, default, radius, halfHeight);
}
