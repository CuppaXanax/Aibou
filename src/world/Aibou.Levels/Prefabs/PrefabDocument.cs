using MemoryPack;

namespace Aibou.Levels.Prefabs;

/// <summary>
/// Represents a schema version 1 reusable prefab document (<c>.aibouprefab.json</c> / <c>.aibouprefab</c>)
/// supporting single-inheritance prefab variants via <see cref="BasePrefabUri"/> and per-entity <see cref="Overrides"/>.
/// </summary>
[MemoryPackable]
public sealed partial class PrefabDocument
{
    /// <summary>
    /// Gets or sets the schema version of the prefab document.
    /// </summary>
    public int Version { get; set; } = 1;

    /// <summary>
    /// Gets or sets the logical name of the prefab.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional URI of a base prefab document that this variant inherits from.
    /// </summary>
    public string? BasePrefabUri { get; set; }

    /// <summary>
    /// Gets or sets the entity definitions introduced or replaced by this prefab.
    /// </summary>
    public LevelEntityDesc[] Entities { get; set; } = [];

    /// <summary>
    /// Gets or sets the signal-bus connections wired between entities in this prefab.
    /// </summary>
    public LevelConnectionDesc[] Connections { get; set; } = [];

    /// <summary>
    /// Gets or sets optional per-entity property overrides or removals applied on top of <see cref="BasePrefabUri"/>.
    /// </summary>
    public PrefabPropertyOverride[]? Overrides { get; set; }
}
