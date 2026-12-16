using Aibou.Rhi;

namespace Aibou.Rendering.Sprites;

/// <summary>
/// Represents a GPU texture paired with its pixel dimensions for 2D sprite rendering.
/// </summary>
/// <param name="Handle">The underlying RHI texture handle.</param>
/// <param name="Width">The texture width in pixels.</param>
/// <param name="Height">The texture height in pixels.</param>
/// <param name="PaletteTexture">Optional RGBA8 palette for indexed textures, with one or more rows.</param>
/// <param name="IndexFormat">Index texture format; R8_UNorm or R8_UInt when a palette is specified.</param>
/// <param name="PaletteRow">Selected palette row.</param>
/// <param name="PaletteIndexOffset">Offset applied only to indices in the cycling sub-range.</param>
/// <param name="Index0Transparent">Whether index zero is transparent before applying the offset.</param>
/// <param name="PaletteCycleStart">First index of the palette cycling sub-range; null inherits the batch setting.</param>
/// <param name="PaletteCycleLength">Length of the cycling sub-range; null inherits the batch setting and zero disables cycling.</param>
public readonly record struct SpriteTexture(
    RhiTextureHandle Handle, uint Width, uint Height,
    RhiTextureHandle PaletteTexture = default, RhiFormat IndexFormat = RhiFormat.Unknown,
    int PaletteRow = 0, byte PaletteIndexOffset = 0, bool Index0Transparent = true,
    byte? PaletteCycleStart = null, ushort? PaletteCycleLength = null)
{
    /// <summary>
    /// Gets an invalid empty <see cref="SpriteTexture"/>.
    /// </summary>
    public static SpriteTexture Invalid => default;

    /// <summary>
    /// Returns <see langword="true"/> when the handle is non-sentinel and both dimensions are positive; it does not verify that the GPU texture is still allocated.
    /// </summary>
    public bool IsValid => Handle.IsValid && Width > 0 && Height > 0;
}
