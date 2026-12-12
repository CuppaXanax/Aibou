using Aibou.Rhi;

namespace Aibou.Rendering.Sprites;

/// <summary>
/// Represents a GPU texture paired with its pixel dimensions for 2D sprite rendering.
/// </summary>
/// <param name="Handle">The underlying RHI texture handle.</param>
/// <param name="Width">The texture width in pixels.</param>
/// <param name="Height">The texture height in pixels.</param>
/// <param name="PaletteTexture">Optional 256-by-1 RGBA8 palette for indexed textures.</param>
/// <param name="IndexFormat">Index texture format; R8_UNorm or R8_UInt when a palette is specified.</param>
public readonly record struct SpriteTexture(
    RhiTextureHandle Handle, uint Width, uint Height,
    RhiTextureHandle PaletteTexture = default, RhiFormat IndexFormat = RhiFormat.Unknown)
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
