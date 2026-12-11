namespace Aibou.Rendering.Sprites;

/// <summary>
/// Specifies horizontal and/or vertical mirroring applied to a drawn sprite's texture coordinates.
/// </summary>
[Flags]
public enum SpriteFlip : byte
{
    /// <summary>
    /// No mirroring.
    /// </summary>
    None = 0,

    /// <summary>
    /// Mirror texture coordinates horizontally.
    /// </summary>
    Horizontal = 1,

    /// <summary>
    /// Mirror texture coordinates vertically.
    /// </summary>
    Vertical = 2
}
