namespace Aibou.Surfaces;

/// <summary>
/// Identifies a composited surface using a strongly typed integer handle.
/// </summary>
/// <param name="Value">Positive surface identifier, or zero/negative when invalid.</param>
public readonly record struct SurfaceId(int Value)
{
    /// <summary>
    /// Gets a value indicating whether this identifier references a valid surface.
    /// </summary>
    public bool IsValid => Value > 0;

    /// <summary>
    /// Gets the sentinel identifier representing no valid surface.
    /// </summary>
    public static SurfaceId Invalid => default;
}
