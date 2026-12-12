namespace Aibou.Rendering.Sprites;

/// <summary>
/// Specifies the texture filtering and address mode used by a <see cref="SpriteBatch"/> flush group.
/// </summary>
public enum SpriteSampler : byte
{
    /// <summary>
    /// Bilinear filtering with clamped texture coordinates.
    /// </summary>
    LinearClamp = 0,

    /// <summary>
    /// Nearest-neighbor (point) filtering with clamped texture coordinates.
    /// </summary>
    PointClamp = 1,

    /// <summary>
    /// Bilinear filtering with repeating texture coordinates.
    /// </summary>
    LinearWrap = 2,

    /// <summary>
    /// Nearest-neighbor (point) filtering with repeating texture coordinates.
    /// </summary>
    PointWrap = 3,

    /// <summary>Bilinear filtering with alternating mirrored texture repeats.</summary>
    LinearMirror = 4,

    /// <summary>Nearest-neighbor filtering with alternating mirrored texture repeats.</summary>
    PointMirror = 5
}
