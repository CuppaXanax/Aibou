using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Describes a primitive 2D collision shape (box, circle, or capsule).
/// </summary>
public readonly struct ColliderShape2D
{
    public enum Kind : byte { Box = 0, Circle = 1, Capsule = 2 }

    public readonly Kind ShapeKind;
    public readonly Vector2 HalfExtents;
    public readonly float Radius;
    public readonly float HalfHeight;

    private ColliderShape2D(Kind kind, Vector2 halfExtents, float radius, float halfHeight)
    {
        ShapeKind = kind;
        HalfExtents = halfExtents;
        Radius = radius;
        HalfHeight = halfHeight;
    }

    public static ColliderShape2D Box(Vector2 halfExtents) => new(Kind.Box, halfExtents, 0f, 0f);
    public static ColliderShape2D Circle(float radius) => new(Kind.Circle, default, radius, 0f);
    public static ColliderShape2D Capsule(float halfHeight, float radius) => new(Kind.Capsule, default, radius, halfHeight);
}
