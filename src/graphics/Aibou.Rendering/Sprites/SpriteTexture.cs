using Aibou.Rhi;

namespace Aibou.Rendering.Sprites;

/// <summary>
/// Represents a GPU texture paired with its pixel dimensions for 2D sprite rendering.
/// </summary>
/// <param name="Handle">The underlying RHI texture handle.</param>
/// <param name="Width">The texture width in pixels.</param>
/// <param name="Height">The texture height in pixels.</param>
public readonly record struct SpriteTexture(RhiTextureHandle Handle, uint Width, uint Height)
{
    /// <summary>
    /// Gets an invalid empty <see cref="SpriteTexture"/>.
    /// </summary>
    public static SpriteTexture Invalid => default;

    /// <summary>
    /// Gets a value indicating whether this texture refers to a valid GPU handle with positive dimensions.
    /// </summary>
    public bool IsValid => Handle.IsValid && Width > 0 && Height > 0;
}
