using Aibou.World;

namespace Aibou.Levels.Streaming;

/// <summary>
/// Receives lifecycle hooks when a spatial streaming cell finishes loading or is about to unload,
/// allowing games to save and restore per-cell entity state (such as opened chests or defeated enemies).
/// </summary>
public interface ILevelCellPersistence
{
    /// <summary>
    /// Invoked immediately before a loaded cell's entities are despawned from <paramref name="world"/>.
    /// </summary>
    /// <param name="coord">The grid coordinate of the cell being unloaded.</param>
    /// <param name="instance">The active <see cref="LevelInstance"/> about to be torn down.</param>
    /// <param name="world">The <see cref="EntityWorld"/> containing the cell's entities.</param>
    void OnCellUnloading(LevelCellCoord coord, LevelInstance instance, EntityWorld world);

    /// <summary>
    /// Invoked immediately after a cell's entities have been spawned and positioned in <paramref name="world"/>.
    /// </summary>
    /// <param name="coord">The grid coordinate of the cell that finished loading.</param>
    /// <param name="instance">The newly loaded <see cref="LevelInstance"/>.</param>
    /// <param name="world">The <see cref="EntityWorld"/> containing the cell's entities.</param>
    void OnCellLoaded(LevelCellCoord coord, LevelInstance instance, EntityWorld world);
}
