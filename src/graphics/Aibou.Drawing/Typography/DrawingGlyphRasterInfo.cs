using System.Numerics;

namespace Aibou.Drawing;

/// <summary>Raster metadata for a glyph, including its raster origin and scaled metrics.</summary>
/// <remarks>The origin is the top-left pixel offset from the glyph origin in drawing coordinates; positive Y points down.</remarks>
public readonly struct DrawingGlyphRasterInfo
{
    /// <summary>Creates immutable raster metadata.</summary>
    public DrawingGlyphRasterInfo(
        int width,
        int height,
        int rowStrideBytes,
        DrawingPixelFormat pixelFormat,
        DrawingAlphaMode alphaMode,
        Vector2 origin,
        DrawingGlyphMetrics metrics)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        ArgumentOutOfRangeException.ThrowIfNegative(rowStrideBytes);
        if (pixelFormat < DrawingPixelFormat.Rgba8Unorm || pixelFormat > DrawingPixelFormat.A8Unorm ||
            alphaMode < DrawingAlphaMode.Premultiplied || alphaMode > DrawingAlphaMode.Straight ||
            !float.IsFinite(origin.X) || !float.IsFinite(origin.Y))
        {
            throw new ArgumentOutOfRangeException(nameof(pixelFormat));
        }

        int bytesPerPixel = pixelFormat == DrawingPixelFormat.A8Unorm ? 1 : 4;
        ArgumentOutOfRangeException.ThrowIfLessThan(rowStrideBytes, checked(width * bytesPerPixel));

        Width = width;
        Height = height;
        RowStrideBytes = rowStrideBytes;
        PixelFormat = pixelFormat;
        AlphaMode = alphaMode;
        Origin = origin;
        Metrics = metrics;
    }

    /// <summary>Gets raster width in pixels.</summary>
    public int Width { get; }
    /// <summary>Gets raster height in pixels.</summary>
    public int Height { get; }
    /// <summary>Gets the positive byte distance between consecutive top-to-bottom rows.</summary>
    public int RowStrideBytes { get; }
    /// <summary>Gets the pixel channel format.</summary>
    public DrawingPixelFormat PixelFormat { get; }
    /// <summary>Gets the color alpha representation.</summary>
    public DrawingAlphaMode AlphaMode { get; }
    /// <summary>Gets the top-left pixel offset from the glyph origin; positive Y points down.</summary>
    public Vector2 Origin { get; }
    /// <summary>Gets scaled glyph advance, bearing, and bounds.</summary>
    public DrawingGlyphMetrics Metrics { get; }

    /// <summary>Gets the minimum number of pixel bytes required, excluding padding after the last row.</summary>
    public int RequiredByteLength =>
        Height == 0 ? 0 : checked((Height - 1) * RowStrideBytes +
            Width * (PixelFormat == DrawingPixelFormat.A8Unorm ? 1 : 4));
}
