using System.Numerics;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// A linear Rec.709 latitude-longitude environment, stored as straight RGB in
/// row-major order with north at the first row. Imported files without
/// chromaticity metadata are assumed to use linear Rec.709.
/// </summary>
public sealed class HdrEnvironment
{
    private readonly Vector3[] _pixels;

    /// <summary>Creates an environment by copying the supplied row-major pixels.</summary>
    public HdrEnvironment(int width, int height, ReadOnlySpan<Vector3> pixels)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        int pixelCount = checked(width * height);
        if (pixels.Length != pixelCount)
        {
            throw new ArgumentException($"Expected exactly {pixelCount} pixels.", nameof(pixels));
        }

        for (int i = 0; i < pixels.Length; i++)
        {
            Vector3 pixel = pixels[i];
            if (!float.IsFinite(pixel.X) || !float.IsFinite(pixel.Y) || !float.IsFinite(pixel.Z))
            {
                throw new ArgumentException($"Pixel {i} contains a non-finite channel.", nameof(pixels));
            }
        }

        Width = width;
        Height = height;
        _pixels = pixels.ToArray();
    }

    /// <summary>Gets the environment width in pixels.</summary>
    public int Width { get; }

    /// <summary>Gets the environment height in pixels.</summary>
    public int Height { get; }

    /// <summary>Gets linear Rec.709 straight RGB pixels, row-major and north-first.</summary>
    public ReadOnlyMemory<Vector3> Pixels => _pixels;
}
