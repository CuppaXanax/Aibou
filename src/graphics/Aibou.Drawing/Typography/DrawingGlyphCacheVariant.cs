using System.Numerics;

namespace Aibou.Drawing;

/// <summary>Immutable raster and variation settings used to distinguish cached glyph variants.</summary>
public readonly struct DrawingGlyphCacheVariant : IEquatable<DrawingGlyphCacheVariant>
{
    private readonly DrawingFontVariations? _variations;

    /// <summary>Gets the default grayscale-coverage cache variant.</summary>
    public static DrawingGlyphCacheVariant Default { get; } =
        new(DrawingFontHintingMode.None, DrawingPixelFormat.A8Unorm, DrawingAlphaMode.Premultiplied);

    /// <summary>Creates cache variant settings.</summary>
    public DrawingGlyphCacheVariant(
        DrawingFontHintingMode hinting = DrawingFontHintingMode.None,
        DrawingPixelFormat pixelFormat = DrawingPixelFormat.A8Unorm,
        DrawingAlphaMode alphaMode = DrawingAlphaMode.Premultiplied,
        Vector2 fractionalOffset = default,
        DrawingFontVariations? variations = null)
    {
        if (hinting < DrawingFontHintingMode.None || hinting > DrawingFontHintingMode.Full ||
            pixelFormat < DrawingPixelFormat.Rgba8Unorm || pixelFormat > DrawingPixelFormat.A8Unorm ||
            alphaMode < DrawingAlphaMode.Premultiplied || alphaMode > DrawingAlphaMode.Straight ||
            !float.IsFinite(fractionalOffset.X) || !float.IsFinite(fractionalOffset.Y) ||
            fractionalOffset.X < 0 || fractionalOffset.X >= 1 ||
            fractionalOffset.Y < 0 || fractionalOffset.Y >= 1)
        {
            throw new ArgumentOutOfRangeException(nameof(fractionalOffset));
        }

        Hinting = hinting;
        PixelFormat = pixelFormat;
        AlphaMode = alphaMode;
        FractionalOffset = fractionalOffset;
        _variations = variations ?? DrawingFontVariations.Empty;
    }

    /// <summary>Gets the requested hinting mode.</summary>
    public DrawingFontHintingMode Hinting { get; }
    /// <summary>Gets the raster pixel format.</summary>
    public DrawingPixelFormat PixelFormat { get; }
    /// <summary>Gets the raster alpha representation.</summary>
    public DrawingAlphaMode AlphaMode { get; }
    /// <summary>Gets the requested fractional glyph-origin phase, in the range [0, 1) per axis.</summary>
    public Vector2 FractionalOffset { get; }
    /// <summary>Gets variation coordinates that distinguish cached glyph shapes.</summary>
    public DrawingFontVariations Variations => _variations ?? DrawingFontVariations.Empty;

    /// <inheritdoc />
    public bool Equals(DrawingGlyphCacheVariant other) =>
        Hinting == other.Hinting && PixelFormat == other.PixelFormat && AlphaMode == other.AlphaMode &&
        FractionalOffset.Equals(other.FractionalOffset) &&
        Variations.Equals(other.Variations);
    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is DrawingGlyphCacheVariant other && Equals(other);
    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Hinting, PixelFormat, AlphaMode, FractionalOffset, Variations);
    /// <summary>Determines whether two raster variants are equal.</summary>
    public static bool operator ==(DrawingGlyphCacheVariant left, DrawingGlyphCacheVariant right) => left.Equals(right);
    /// <summary>Determines whether two raster variants are not equal.</summary>
    public static bool operator !=(DrawingGlyphCacheVariant left, DrawingGlyphCacheVariant right) => !left.Equals(right);
}
