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
        int rowStrideBytes = 0,
        Vector2 origin = default,
        DrawingFontVariations? variations = null)
    {
        if (!Enum.IsDefined(hinting) || !Enum.IsDefined(pixelFormat) || !Enum.IsDefined(alphaMode) ||
            rowStrideBytes < 0 || !float.IsFinite(origin.X) || !float.IsFinite(origin.Y))
        {
            throw new ArgumentOutOfRangeException(nameof(hinting));
        }

        Hinting = hinting;
        PixelFormat = pixelFormat;
        AlphaMode = alphaMode;
        RowStrideBytes = rowStrideBytes;
        Origin = origin;
        _variations = variations ?? DrawingFontVariations.Empty;
    }

    /// <summary>Gets the requested hinting mode.</summary>
    public DrawingFontHintingMode Hinting { get; }
    /// <summary>Gets the raster pixel format.</summary>
    public DrawingPixelFormat PixelFormat { get; }
    /// <summary>Gets the raster alpha representation.</summary>
    public DrawingAlphaMode AlphaMode { get; }
    /// <summary>Gets the requested row stride, or zero when unspecified.</summary>
    public int RowStrideBytes { get; }
    /// <summary>Gets the raster origin relative to the glyph origin.</summary>
    public Vector2 Origin { get; }
    /// <summary>Gets variation coordinates that distinguish cached glyph shapes.</summary>
    public DrawingFontVariations Variations => _variations ?? DrawingFontVariations.Empty;

    /// <inheritdoc />
    public bool Equals(DrawingGlyphCacheVariant other) =>
        Hinting == other.Hinting && PixelFormat == other.PixelFormat && AlphaMode == other.AlphaMode &&
        RowStrideBytes == other.RowStrideBytes && Origin.Equals(other.Origin) &&
        Variations.Equals(other.Variations);
    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is DrawingGlyphCacheVariant other && Equals(other);
    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Hinting, PixelFormat, AlphaMode, RowStrideBytes, Origin, Variations);
    /// <summary>Determines whether two raster variants are equal.</summary>
    public static bool operator ==(DrawingGlyphCacheVariant left, DrawingGlyphCacheVariant right) => left.Equals(right);
    /// <summary>Determines whether two raster variants are not equal.</summary>
    public static bool operator !=(DrawingGlyphCacheVariant left, DrawingGlyphCacheVariant right) => !left.Equals(right);
}
