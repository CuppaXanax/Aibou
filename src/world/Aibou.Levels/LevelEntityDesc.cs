using MemoryPack;

namespace Aibou.Levels;

/// <summary>
/// Describes a single entity entry inside a <see cref="LevelDocument"/>.
/// </summary>
[MemoryPackable]
public sealed partial class LevelEntityDesc
{
    /// <summary>
    /// Gets or sets the level-unique identifier used to resolve hierarchy parents and signal connections.
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional display name assigned to the spawned entity. Defaults to <see cref="Id"/> when omitted.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets the optional parent entity identifier within the same <see cref="LevelDocument"/>.
    /// </summary>
    public string? Parent { get; set; }

    /// <summary>
    /// Gets or sets the local transform of the entity.
    /// </summary>
    public LevelTransformDesc? Transform { get; set; }

    /// <summary>
    /// Gets or sets the optional model asset URI (such as a <c>.glb</c> resource) attached as <see cref="Aibou.World.Components.RenderModelData"/>.
    /// </summary>
    public string? Model { get; set; }

    /// <summary>
    /// Gets or sets the optional 3D collider definition attached to the entity.
    /// </summary>
    public LevelColliderDesc? Collider { get; set; }

    /// <summary>
    /// Gets or sets custom component descriptors applied through registered <see cref="ILevelComponentFactory"/> implementations.
    /// </summary>
    public LevelComponentDesc[]? Components { get; set; }

    /// <summary>
    /// Gets or sets the optional local two-dimensional transform of the entity.
    /// </summary>
    public LevelTransform2DDesc? Transform2D { get; set; }

    /// <summary>
    /// Gets or sets the optional 2D collider definition attached to the entity.
    /// </summary>
    public LevelCollider2DDesc? Collider2D { get; set; }
}
