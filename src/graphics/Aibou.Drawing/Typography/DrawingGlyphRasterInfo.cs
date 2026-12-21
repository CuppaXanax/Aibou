using System.Numerics;

namespace Aibou.Drawing;

/// <summary>Raster metadata for a glyph, including its raster origin and scaled metrics.</summary>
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
        if (!Enum.IsDefined(pixelFormat) || !Enum.IsDefined(alphaMode) ||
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
    /// <summary>Gets the byte distance between consecutive rows.</summary>
    public int RowStrideBytes { get; }
    /// <summary>Gets the pixel channel format.</summary>
    public DrawingPixelFormat PixelFormat { get; }
    /// <summary>Gets the color alpha representation.</summary>
    public DrawingAlphaMode AlphaMode { get; }
    /// <summary>Gets the raster origin relative to the glyph origin.</summary>
    public Vector2 Origin { get; }
    /// <summary>Gets scaled glyph advance, bearing, and bounds.</summary>
    public DrawingGlyphMetrics Metrics { get; }

    internal int RequiredByteLength =>
        Height == 0 ? 0 : checked((Height - 1) * RowStrideBytes +
            Width * (PixelFormat == DrawingPixelFormat.A8Unorm ? 1 : 4));
}
