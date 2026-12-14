namespace Aibou.Levels.Streaming;

/// <summary>
/// Represents the runtime streaming lifecycle state of a spatial level cell.
/// </summary>
public enum LevelCellState
{
    /// <summary>The cell is not loaded and has no live entities in the world.</summary>
    Unloaded = 0,

    /// <summary>The cell is currently being loaded asynchronously.</summary>
    Loading = 1,

    /// <summary>The cell is loaded and its entities are active in the world.</summary>
    Loaded = 2,

    /// <summary>The cell is currently tearing down and despawning its entities.</summary>
    Unloading = 3,

    /// <summary>The last load attempt for this cell failed.</summary>
    Failed = 4
}
