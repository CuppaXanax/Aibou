using Aibou.World;

namespace Aibou.Levels;

/// <summary>
/// Represents a loaded level instance, mapping string entity identifiers from the source <see cref="LevelDocument"/> to live <see cref="EntityId"/> handles.
/// </summary>
public sealed class LevelInstance
{
    private readonly Dictionary<string, EntityId> _entities;

    /// <summary>
    /// Gets the logical name of the loaded level.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the schema version of the loaded level document.
    /// </summary>
    public int Version { get; }

    /// <summary>
    /// Gets the read-only map from level entity identifiers to spawned <see cref="EntityId"/> handles.
    /// </summary>
    public IReadOnlyDictionary<string, EntityId> Entities => _entities;

    /// <summary>
    /// Gets the total number of entities spawned by this level instance.
    /// </summary>
    public int EntityCount => _entities.Count;

    /// <summary>
    /// Gets the number of signal connections wired by this level instance.
    /// </summary>
    public int ConnectionCount { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="LevelInstance"/> class.
    /// </summary>
    public LevelInstance(string name, int version, Dictionary<string, EntityId> entities, int connectionCount)
    {
        Name = name;
        Version = version;
        _entities = entities;
        ConnectionCount = connectionCount;
    }

    /// <summary>
    /// Attempts to resolve a level entity identifier to its spawned <see cref="EntityId"/>.
    /// </summary>
    public bool TryGetEntity(string id, out EntityId entityId)
    {
        if (string.IsNullOrEmpty(id))
        {
            entityId = EntityId.Invalid;
            return false;
        }
        return _entities.TryGetValue(id, out entityId);
    }

    /// <summary>
    /// Resolves a level entity identifier to its spawned <see cref="EntityId"/>, throwing if not found.
    /// </summary>
    public EntityId GetEntity(string id)
    {
        if (!TryGetEntity(id, out var entityId))
            throw new KeyNotFoundException($"Level '{Name}' does not contain an entity with id '{id}'.");
        return entityId;
    }
}
