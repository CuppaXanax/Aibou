namespace Aibou.UI;

/// <summary>
/// Represents an 8-bit per channel RGBA color for retained UI elements.
/// </summary>
/// <param name="R">Red channel in the range 0..255.</param>
/// <param name="G">Green channel in the range 0..255.</param>
/// <param name="B">Blue channel in the range 0..255.</param>
/// <param name="A">Alpha channel in the range 0..255.</param>
public readonly record struct UiColor(byte R, byte G, byte B, byte A = 255)
{
    /// <summary>Gets fully transparent black (<c>0x00000000</c>).</summary>
    public static UiColor Transparent => new(0, 0, 0, 0);

    /// <summary>Gets opaque black.</summary>
    public static UiColor Black => new(0, 0, 0, 255);

    /// <summary>Gets opaque white.</summary>
    public static UiColor White => new(255, 255, 255, 255);

    /// <summary>Gets opaque medium gray.</summary>
    public static UiColor Gray => new(128, 128, 128, 255);

    /// <summary>Gets opaque dark gray.</summary>
    public static UiColor DarkGray => new(48, 52, 64, 255);

    /// <summary>Gets opaque light gray.</summary>
    public static UiColor LightGray => new(200, 204, 212, 255);

    /// <summary>Gets opaque accent blue.</summary>
    public static UiColor Blue => new(52, 120, 246, 255);

    /// <summary>Gets opaque accent green.</summary>
    public static UiColor Green => new(46, 184, 92, 255);

    /// <summary>Gets opaque accent red.</summary>
    public static UiColor Red => new(224, 68, 68, 255);

    /// <summary>Gets opaque accent yellow.</summary>
    public static UiColor Yellow => new(245, 196, 48, 255);

    /// <summary>
    /// Packs this color into a 32-bit RGBA8 integer (<c>0xRRGGBBAA</c>).
    /// </summary>
    /// <returns>The packed RGBA8 value.</returns>
    public uint ToRgba8() => ((uint)R << 24) | ((uint)G << 16) | ((uint)B << 8) | A;

    /// <summary>
    /// Unpacks a 32-bit RGBA8 integer (<c>0xRRGGBBAA</c>) into a <see cref="UiColor"/>.
    /// </summary>
    /// <param name="rgba">The packed RGBA8 value.</param>
    /// <returns>The unpacked <see cref="UiColor"/>.</returns>
    public static UiColor FromRgba8(uint rgba) =>
        new((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8), (byte)rgba);
}
