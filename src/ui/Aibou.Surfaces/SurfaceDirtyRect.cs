namespace Aibou.Surfaces;

/// <summary>
/// Represents an axis-aligned integer pixel region within an <see cref="ISurface"/> that requires upload or recomposition.
/// </summary>
/// <param name="X">Left edge in pixels.</param>
/// <param name="Y">Top edge in pixels.</param>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
public readonly record struct SurfaceDirtyRect(int X, int Y, int Width, int Height)
{
    /// <summary>
    /// Gets an empty dirty rectangle covering zero pixels.
    /// </summary>
    public static SurfaceDirtyRect Empty => default;

    /// <summary>
    /// Gets a value indicating whether this rectangle has non-positive width or height.
    /// </summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>
    /// Gets the exclusive right edge in pixels.
    /// </summary>
    public int Right => X + Width;

    /// <summary>
    /// Gets the exclusive bottom edge in pixels.
    /// </summary>
    public int Bottom => Y + Height;

    /// <summary>
    /// Returns the smallest rectangle that encloses both this rectangle and <paramref name="other"/>.
    /// </summary>
    /// <param name="other">The rectangle to merge with this rectangle.</param>
    /// <returns>The bounding union of the two rectangles.</returns>
    public SurfaceDirtyRect Union(SurfaceDirtyRect other)
    {
        if (IsEmpty)
        {
            return other;
        }

        if (other.IsEmpty)
        {
            return this;
        }

        int minX = Math.Min(X, other.X);
        int minY = Math.Min(Y, other.Y);
        int maxRight = Math.Max(Right, other.Right);
        int maxBottom = Math.Max(Bottom, other.Bottom);
        return new SurfaceDirtyRect(minX, minY, maxRight - minX, maxBottom - minY);
    }
}
