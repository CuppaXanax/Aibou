namespace Aibou.UI;

/// <summary>
/// Represents an axis-aligned floating-point layout rectangle in surface-local pixels.
/// </summary>
/// <param name="X">Left edge in pixels.</param>
/// <param name="Y">Top edge in pixels.</param>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
public readonly record struct UiRect(float X, float Y, float Width, float Height)
{
    /// <summary>Gets an empty rectangle at the origin.</summary>
    public static UiRect Empty => default;

    /// <summary>Gets the exclusive right edge in pixels.</summary>
    public float Right => X + Width;

    /// <summary>Gets the exclusive bottom edge in pixels.</summary>
    public float Bottom => Y + Height;

    /// <summary>Gets a value indicating whether this rectangle has non-positive width or height.</summary>
    public bool IsEmpty => Width <= 0f || Height <= 0f;

    /// <summary>
    /// Determines whether the point (<paramref name="x"/>, <paramref name="y"/>) lies within this rectangle.
    /// </summary>
    /// <param name="x">Horizontal coordinate in pixels.</param>
    /// <param name="y">Vertical coordinate in pixels.</param>
    /// <returns><see langword="true"/> if the point lies inside this rectangle; otherwise <see langword="false"/>.</returns>
    public bool Contains(float x, float y) => x >= X && x < Right && y >= Y && y < Bottom;
}
