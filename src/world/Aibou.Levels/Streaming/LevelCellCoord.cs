using System.Globalization;

namespace Aibou.Levels.Streaming;

/// <summary>
/// Identifies a discrete 2D spatial streaming cell on the XZ plane.
/// </summary>
/// <param name="X">The cell index along the global X axis.</param>
/// <param name="Z">The cell index along the global Z axis.</param>
public readonly record struct LevelCellCoord(int X, int Z)
{
    /// <summary>
    /// Formats this cell coordinate as a stable invariant string key (<c>"X,Z"</c>).
    /// </summary>
    /// <returns>The invariant key string for this coordinate.</returns>
    public string ToKey() => string.Create(CultureInfo.InvariantCulture, $"{X},{Z}");
}
