namespace Aibou.Surfaces;

/// <summary>
/// Identifies a composited surface using a strongly typed integer handle.
/// </summary>
/// <param name="Value">Positive surface identifier, or zero/negative when invalid.</param>
public readonly record struct SurfaceId(int Value)
{
    /// <summary>Returns <see langword="true"/> when <see cref="Value"/> is positive; it does not check whether a surface registry currently contains the ID.</summary>
    public bool IsValid => Value > 0;

    /// <summary>
    /// Gets the sentinel identifier representing no valid surface.
    /// </summary>
    public static SurfaceId Invalid => default;
}
