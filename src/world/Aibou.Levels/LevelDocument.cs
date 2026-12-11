using MemoryPack;

namespace Aibou.Levels;

/// <summary>
/// Represents a schema version 1 level document describing entities, transforms, models, colliders, custom components, and signal connections.
/// </summary>
[MemoryPackable]
public sealed partial class LevelDocument
{
    /// <summary>
    /// Gets or sets the schema version of the level document.
    /// </summary>
    public int Version { get; set; } = 1;

    /// <summary>
    /// Gets or sets the logical name of the level.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the list of entity definitions to spawn when loading this level.
    /// </summary>
    public LevelEntityDesc[] Entities { get; set; } = [];

    /// <summary>
    /// Gets or sets the list of signal-bus connections wired between entities after spawning.
    /// </summary>
    public LevelConnectionDesc[] Connections { get; set; } = [];
}
