namespace Aibou.Animation.Vector;

internal static class VectorInkMaskValidation
{
    public static int Validate(ReadOnlySpan<byte> mask, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        int pixelCount = checked(width * height);
        if (mask.Length != pixelCount)
        {
            throw new ArgumentException($"Expected exactly {pixelCount} row-major mask bytes.", nameof(mask));
        }
        return pixelCount;
    }
}
