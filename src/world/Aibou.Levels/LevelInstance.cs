using Aibou.World;

namespace Aibou.Levels;

/// <summary>
/// Represents a loaded level instance, mapping string entity identifiers from the source <see cref="LevelDocument"/> to live <see cref="EntityId"/> handles.
/// </summary>
public sealed class LevelInstance
{
    private readonly Dictionary<string, EntityId> _entities;
    private readonly Action[] _resourceReleases;
    private readonly object _resourceLock = new();
    private EntityWorld? _resourceWorld;
    private Action? _resetHandler;
    private bool _resourcesReleased;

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
        : this(name, version, entities, connectionCount, [])
    {
    }

    internal LevelInstance(
        string name,
        int version,
        Dictionary<string, EntityId> entities,
        int connectionCount,
        IReadOnlyList<Action> resourceReleases)
    {
        Name = name;
        Version = version;
        _entities = entities;
        ConnectionCount = connectionCount;
        _resourceReleases = resourceReleases.Count == 0 ? [] : resourceReleases.ToArray();
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Release every owned resource even if one release callback fails.")]
    internal void ReleaseResources()
    {
        lock (_resourceLock)
        {
            if (_resourcesReleased)
            {
                return;
            }

            _resourcesReleased = true;

            if (_resourceWorld is not null && _resetHandler is not null)
            {
                _resourceWorld.OnReset -= _resetHandler;
            }

            _resourceWorld = null;
            _resetHandler = null;
        }

        List<Exception>? errors = null;
        for (int i = _resourceReleases.Length - 1; i >= 0; i--)
        {
            try
            {
                _resourceReleases[i]();
            }
            catch (Exception ex)
            {
                errors ??= [];
                errors.Add(ex);
            }
        }

        if (errors is not null)
        {
            throw new AggregateException("One or more level-owned resources failed to release.", errors);
        }
    }

    internal void AttachToWorld(EntityWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (_resourceReleases.Length == 0)
        {
            return;
        }

        lock (_resourceLock)
        {
            ObjectDisposedException.ThrowIf(_resourcesReleased, this);
            if (_resourceWorld is not null)
            {
                throw new InvalidOperationException("The level instance is already attached to a world.");
            }

            _resourceWorld = world;
            _resetHandler = ReleaseResources;
            world.OnReset += _resetHandler;
        }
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
        {
            throw new KeyNotFoundException($"Level '{Name}' does not contain an entity with id '{id}'.");
        }

        return entityId;
    }
}
