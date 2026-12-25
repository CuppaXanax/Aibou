using System.Numerics;

namespace Aibou.Cinematics.Movie;

/// <summary>Exports linear RGB image data using the cinematic OpenEXR encoder.</summary>
public static class LinearImageExport
{
    /// <summary>Writes linear RGB pixels as an uncompressed, half-float OpenEXR image.</summary>
    /// <param name="destination">The writable destination stream.</param>
    /// <param name="pixels">Scene-linear RGB pixels in row-major order.</param>
    /// <param name="width">Image width in pixels.</param>
    /// <param name="height">Image height in pixels.</param>
    public static void WriteExrHalf(
        Stream destination,
        ReadOnlySpan<Vector3> pixels,
        int width,
        int height)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (!destination.CanWrite)
        {
            throw new ArgumentException("The destination stream must be writable.", nameof(destination));
        }

        int pixelCount = checked(width * height);
        if (pixels.Length < pixelCount)
        {
            throw new ArgumentException(
                $"The pixel buffer must contain at least {pixelCount} RGB pixels.",
                nameof(pixels));
        }

        float[] rgba = new float[checked(pixelCount * 4)];
        for (int i = 0, offset = 0; i < pixelCount; i++, offset += 4)
        {
            Vector3 pixel = pixels[i];
            rgba[offset] = pixel.X;
            rgba[offset + 1] = pixel.Y;
            rgba[offset + 2] = pixel.Z;
            rgba[offset + 3] = 1f;
        }

        MovieImageWriter.WriteExrHalf(destination, rgba, width, height);
    }
}
