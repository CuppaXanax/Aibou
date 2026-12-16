namespace Aibou.Compositing;

/// <summary>Linear straight-RGB color key with an inclusive Euclidean tolerance.</summary>
public readonly record struct ColorKey(float R, float G, float B, float Tolerance = 0)
{
    /// <summary>Creates and validates a color key.</summary>
    public static ColorKey Create(float r, float g, float b, float tolerance = 0)
    {
        if (!float.IsFinite(r) || !float.IsFinite(g) || !float.IsFinite(b)
            || !float.IsFinite(tolerance) || tolerance < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tolerance), "Key values must be finite and tolerance nonnegative.");
        }

        return new ColorKey(r, g, b, tolerance);
    }
}
