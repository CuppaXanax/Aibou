using MemoryPack;

namespace Aibou.Levels.Prefabs;

/// <summary>
/// Describes a property override or removal applied to an inherited entity from a base <see cref="PrefabDocument"/>.
/// </summary>
[MemoryPackable]
public sealed partial class PrefabPropertyOverride
{
    /// <summary>
    /// Gets or sets the identifier of the base prefab entity targeted by this override.
    /// </summary>
    public string EntityId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the replacement local transform, or <see langword="null"/> to inherit the base entity transform.
    /// </summary>
    public LevelTransformDesc? Transform { get; set; }

    /// <summary>
    /// Gets or sets the replacement model asset URI, or <see langword="null"/> to inherit the base entity model.
    /// </summary>
    public string? Model { get; set; }

    /// <summary>
    /// Gets or sets component descriptors merged by <see cref="LevelComponentDesc.Type"/> onto the base entity, or <see langword="null"/> to inherit unchanged.
    /// </summary>
    public LevelComponentDesc[]? Components { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the targeted entity (and its descendants) should be removed from the resolved prefab.
    /// </summary>
    public bool Removed { get; set; }
}
