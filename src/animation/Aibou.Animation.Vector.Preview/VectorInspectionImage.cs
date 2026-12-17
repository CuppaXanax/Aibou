namespace Aibou.Animation.Vector;

/// <summary>An immutable, tightly packed top-left-origin RGBA8 image with straight alpha.</summary>
public sealed class VectorInspectionImage
{
    private readonly byte[] _pixels;

    /// <summary>Copies tightly packed RGBA8 pixels in row-major, top-left-origin order.</summary>
    /// <param name="width">Image width in pixels.</param>
    /// <param name="height">Image height in pixels.</param>
    /// <param name="rgba8">Exactly <c>width * height * 4</c> straight-alpha bytes.</param>
    public VectorInspectionImage(int width, int height, ReadOnlySpan<byte> rgba8)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        int length = checked(width * height * 4);
        if (rgba8.Length != length)
        {
            throw new ArgumentException($"Expected exactly {length} RGBA8 bytes.", nameof(rgba8));
        }

        Width = width;
        Height = height;
        _pixels = rgba8.ToArray();
    }

    /// <summary>Gets image width in pixels.</summary>
    public int Width { get; }
    /// <summary>Gets image height in pixels.</summary>
    public int Height { get; }
    /// <summary>Gets the tightly packed byte stride, always <c>Width * 4</c>.</summary>
    public int RowStrideBytes => checked(Width * 4);
    /// <summary>Gets immutable row-major RGBA8 pixels with straight alpha.</summary>
    public ReadOnlyMemory<byte> Pixels => _pixels;

    internal byte[] CopyPixels() => (byte[])_pixels.Clone();
}
