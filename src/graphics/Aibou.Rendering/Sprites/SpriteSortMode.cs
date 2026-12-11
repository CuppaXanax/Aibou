namespace Aibou.Rendering.Sprites;

/// <summary>
/// Specifies how sprites queued between <see cref="SpriteBatch.Begin"/> and <see cref="SpriteBatch.End"/> are ordered before drawing.
/// </summary>
public enum SpriteSortMode : byte
{
    /// <summary>
    /// Preserves submission order and coalesces adjacent draws that share the same texture.
    /// </summary>
    Deferred = 0,

    /// <summary>
    /// Emits each sprite in exact submission order without batch coalescing across separate submissions.
    /// </summary>
    Immediate = 1,

    /// <summary>
    /// Groups sprites by GPU texture handle to minimize state changes.
    /// </summary>
    Texture = 2,

    /// <summary>
    /// Sorts sprites from greatest depth to smallest depth (back-to-front painter's order).
    /// </summary>
    BackToFront = 3,

    /// <summary>
    /// Sorts sprites from smallest depth to greatest depth (front-to-back).
    /// </summary>
    FrontToBack = 4
}
