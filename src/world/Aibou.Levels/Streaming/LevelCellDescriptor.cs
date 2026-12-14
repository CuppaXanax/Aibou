using System.Numerics;

namespace Aibou.Levels.Streaming;

/// <summary>
/// Describes a single streamable spatial cell entry within a <see cref="LevelStreamingManifest"/>.
/// </summary>
public sealed class LevelCellDescriptor
{
    /// <summary>
    /// Gets or sets the grid coordinate of the cell.
    /// </summary>
    public LevelCellCoord Coord { get; set; }

    /// <summary>
    /// Gets or sets the content URI of the level document (<c>.aiboulvl</c> or <c>.aiboulvl.json</c>) loaded for this cell.
    /// </summary>
    public string LevelUri { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the world-space anchor offset of this cell relative to the initial world origin.
    /// </summary>
    public Vector3 WorldOffset { get; set; } = Vector3.Zero;
}
