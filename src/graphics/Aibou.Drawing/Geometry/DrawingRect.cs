using System.Numerics;

namespace Aibou.Drawing;

/// <summary>An axis-aligned rectangle in 2D coordinates.</summary>
public readonly struct DrawingRect(float x, float y, float width, float height) : IEquatable<DrawingRect>
{
    /// <summary>Gets the left coordinate.</summary>
    public readonly float X = x;
    /// <summary>Gets the top coordinate.</summary>
    public readonly float Y = y;
    /// <summary>Gets the rectangle width.</summary>
    public readonly float Width = width;
    /// <summary>Gets the rectangle height.</summary>
    public readonly float Height = height;
    /// <summary>Gets whether either dimension is not positive.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;
    /// <summary>Gets the minimum corner.</summary>
    public Vector2 Min => new(X, Y);
    /// <summary>Gets the maximum corner.</summary>
    public Vector2 Max => new(X + Width, Y + Height);
    /// <summary>Tests whether a point lies in this rectangle.</summary>
    public bool Contains(Vector2 point) => point.X >= X && point.Y >= Y && point.X <= X + Width && point.Y <= Y + Height;
    /// <summary>Tests whether this rectangle overlaps another rectangle.</summary>
    public bool Intersects(DrawingRect other) => X < other.X + other.Width && X + Width > other.X && Y < other.Y + other.Height && Y + Height > other.Y;
    /// <summary>Returns the smallest rectangle containing both rectangles.</summary>
    public DrawingRect Union(DrawingRect other)
    {
        if (IsEmpty)
        {
            return other;
        }

        if (other.IsEmpty)
        {
            return this;
        }

        float x = MathF.Min(X, other.X), y = MathF.Min(Y, other.Y);
        return new(x, y, MathF.Max(X + Width, other.X + other.Width) - x, MathF.Max(Y + Height, other.Y + other.Height) - y);
    }
    /// <summary>Expands all sides by the specified amount.</summary>
    public DrawingRect Inflate(float amount) => new(X - amount, Y - amount, Width + amount * 2, Height + amount * 2);
    /// <inheritdoc />
    public bool Equals(DrawingRect other) => X.Equals(other.X) && Y.Equals(other.Y) && Width.Equals(other.Width) && Height.Equals(other.Height);
    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is DrawingRect other && Equals(other);
    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(X, Y, Width, Height);
    /// <summary>Compares two rectangles for equality.</summary>
    public static bool operator ==(DrawingRect left, DrawingRect right) => left.Equals(right);
    /// <summary>Compares two rectangles for inequality.</summary>
    public static bool operator !=(DrawingRect left, DrawingRect right) => !left.Equals(right);
}
