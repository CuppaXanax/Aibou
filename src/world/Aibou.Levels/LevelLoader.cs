using System.Buffers;
using System.Text.Json;
using Aibou.Content;
using Aibou.World;
using MemoryPack;

namespace Aibou.Levels;

/// <summary>
/// Loads schema version 1 binary MemoryPack level documents (<c>.aiboulvl</c>) from <see cref="IContentProvider"/> streams into an <see cref="EntityWorld"/>,
/// spawning entities, running registered <see cref="ILevelEntityFeature"/> and <see cref="ILevelComponentFactory"/> handlers,
/// and wiring <see cref="SignalBus"/> connections.
/// </summary>
public sealed class LevelLoader
{
    private readonly List<IContentProvider> _providers = [];
    private readonly IContentManager? _contentManager;
    private readonly Dictionary<string, ILevelComponentFactory> _componentFactories = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ILevelEntityFeature> _features = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="LevelLoader"/> class with a single <see cref="IContentProvider"/>.
    /// </summary>
    public LevelLoader(IContentProvider contentProvider, IContentManager? contentManager = null)
    {
        ArgumentNullException.ThrowIfNull(contentProvider);
        _providers.Add(contentProvider);
        _contentManager = contentManager;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="LevelLoader"/> class with multiple <see cref="IContentProvider"/> instances.
    /// </summary>
    public LevelLoader(IEnumerable<IContentProvider> contentProviders, IContentManager? contentManager = null)
    {
        ArgumentNullException.ThrowIfNull(contentProviders);
        _providers.AddRange(contentProviders);
        _contentManager = contentManager;
    }

    /// <summary>
    /// Registers an explicit, reflection-free component factory for level document <see cref="LevelEntityDesc.Components"/> entries.
    /// </summary>
    public LevelLoader RegisterComponentFactory(ILevelComponentFactory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (string.IsNullOrWhiteSpace(factory.TypeKey))
            throw new ArgumentException("Component factory TypeKey cannot be null or whitespace.", nameof(factory));

        _componentFactories[factory.TypeKey] = factory;
        return this;
    }

    /// <summary>
    /// Registers an opt-in <see cref="ILevelEntityFeature"/> handler executed in ascending <see cref="ILevelEntityFeature.Order"/> during level loading.
    /// </summary>
    public LevelLoader UseFeature(ILevelEntityFeature feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        _features.Add(feature);
        return this;
    }

    /// <summary>
    /// Reads a binary MemoryPack level document (<c>.aiboulvl</c>) from the registered <see cref="IContentProvider"/> chain and populates <paramref name="world"/>.
    /// </summary>
    /// <remarks>
    /// The document bytes are read exclusively through <see cref="IContentProvider.OpenReadAsync"/>, so loading works identically on desktop and <c>browser-wasm</c> hosts.
    /// </remarks>
    public async Task<LevelInstance> LoadAsync(EntityWorld world, string uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);

        LevelLoadPreparation prepared = await PrepareAsync(uri, cancellationToken).ConfigureAwait(false);
        return await CommitAsync(world, prepared, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads and deserializes a level without mutating a world.
    /// </summary>
    public async Task<LevelLoadPreparation> PrepareAsync(string uri, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);

        IContentProvider? provider = null;
        for (int i = 0; i < _providers.Count; i++)
        {
            if (_providers[i].CanHandle(uri))
            {
                provider = _providers[i];
                break;
            }
        }

        if (provider is null)
            throw new InvalidOperationException($"No IContentProvider registered in LevelLoader can handle URI '{uri}'.");

        LevelDocument document;
        await using (Stream stream = await provider.OpenReadAsync(uri, cancellationToken).ConfigureAwait(false))
        {
            (byte[] buffer, int length) = await ReadToPooledBufferAsync(stream, cancellationToken).ConfigureAwait(false);
            try
            {
                document = DeserializeCore(buffer.AsSpan(0, length), uri);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        return new LevelLoadPreparation(document, uri);
    }

    internal async Task<LevelLoadPreparation> PrepareStreamAsync(string uri, CancellationToken cancellationToken)
    {
        var result = await PrepareAsync(uri, cancellationToken).ConfigureAwait(false);
        foreach (var feature in _features.OrderBy(static f => f.Order))
        {
            for (int i = 0; i < result.Document.Entities.Length; i++)
            {
                var desc = result.Document.Entities[i];
                if (!feature.Handles(desc)) continue;
                if (feature is not IStreamingLevelFeature streaming)
                    throw new NotSupportedException($"Streaming requires {nameof(IStreamingLevelFeature)} for {feature.GetType().Name}.");
                var apply = await streaming.PrepareAsync(desc, _contentManager, cancellationToken).ConfigureAwait(false);
                result.Mutations.Add((i, apply));
            }
        }
        return result;
    }

    internal LevelInstance CommitStream(EntityWorld world, LevelLoadPreparation prepared, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = LoadDocumentCoreAsync(world, prepared.Document, prepared.Uri, cancellationToken, prepared);
        if (!result.IsCompleted) throw new InvalidOperationException("Prepared level commits must complete synchronously.");
        return result.GetAwaiter().GetResult();
    }

    /// <summary>
    /// Commits previously prepared level data to <paramref name="world"/>.
    /// </summary>
    public Task<LevelInstance> CommitAsync(
        EntityWorld world,
        LevelLoadPreparation preparation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(preparation);
        return LoadDocumentCoreAsync(world, preparation.Document, preparation.Uri, cancellationToken);
    }

    /// <summary>
    /// Deserializes a binary MemoryPack level document from raw bytes and populates <paramref name="world"/>.
    /// </summary>
    public Task<LevelInstance> LoadFromBytesAsync(
        EntityWorld world,
        ReadOnlySpan<byte> data,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(world);

        LevelDocument document = Deserialize(data);
        return LoadDocumentAsync(world, document, cancellationToken);
    }

    /// <summary>
    /// Serializes <paramref name="document"/> into the binary MemoryPack <c>.aiboulvl</c> level format.
    /// </summary>
    /// <param name="document">The level document to serialize.</param>
    /// <returns>The serialized level document bytes.</returns>
    public static byte[] Serialize(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return MemoryPackSerializer.Serialize(document);
    }

    /// <summary>
    /// Serializes <paramref name="document"/> into the canonical diffable JSON authoring format (<c>.aiboulvl.json</c>).
    /// </summary>
    /// <param name="document">The level document to serialize.</param>
    /// <returns>The indented JSON representation of <paramref name="document"/>.</returns>
    public static string SerializeJson(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return JsonSerializer.Serialize(document, LevelJsonContext.Default.LevelDocument);
    }

    /// <summary>
    /// Serializes <paramref name="document"/> into UTF-8 bytes of the canonical diffable JSON authoring format (<c>.aiboulvl.json</c>).
    /// </summary>
    /// <param name="document">The level document to serialize.</param>
    /// <returns>The UTF-8 encoded indented JSON bytes.</returns>
    public static byte[] SerializeJsonUtf8(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return JsonSerializer.SerializeToUtf8Bytes(document, LevelJsonContext.Default.LevelDocument);
    }

    /// <summary>
    /// Deserializes a <see cref="LevelDocument"/> from diffable JSON authoring text (<c>.aiboulvl.json</c>).
    /// </summary>
    /// <param name="json">The JSON level document text.</param>
    /// <returns>The deserialized level document.</returns>
    /// <exception cref="InvalidDataException">The JSON is empty, malformed, or deserializes to <see langword="null"/>.</exception>
    public static LevelDocument DeserializeJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException("Level JSON payload is empty.");
        }

        try
        {
            LevelDocument? document = JsonSerializer.Deserialize(json, LevelJsonContext.Default.LevelDocument);
            return document ?? throw new InvalidDataException("Level JSON payload deserialized to null.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Level JSON payload is not a valid JSON level document.", ex);
        }
    }

    /// <summary>
    /// Deserializes a <see cref="LevelDocument"/> from UTF-8 bytes of the diffable JSON authoring format (<c>.aiboulvl.json</c>).
    /// </summary>
    /// <param name="utf8Json">The UTF-8 JSON bytes.</param>
    /// <returns>The deserialized level document.</returns>
    /// <exception cref="InvalidDataException">The JSON is empty, malformed, or deserializes to <see langword="null"/>.</exception>
    public static LevelDocument DeserializeJson(ReadOnlySpan<byte> utf8Json) => DeserializeJsonCore(utf8Json, uri: null);

    /// <summary>
    /// Deserializes a <see cref="LevelDocument"/> from either cooked binary MemoryPack (<c>.aiboulvl</c>) or diffable UTF-8 JSON (<c>.aiboulvl.json</c>) bytes.
    /// </summary>
    /// <param name="data">The serialized level document bytes.</param>
    /// <returns>The deserialized level document.</returns>
    /// <exception cref="InvalidDataException">The payload is empty, malformed, or deserializes to <see langword="null"/>.</exception>
    public static LevelDocument Deserialize(ReadOnlySpan<byte> data) => DeserializeCore(data, uri: null);

    private static LevelDocument DeserializeCore(ReadOnlySpan<byte> data, string? uri)
    {
        string source = uri is null ? "Level payload" : $"Level document '{uri}'";
        if (data.IsEmpty)
            throw new InvalidDataException($"{source} is empty.");

        if ((uri is not null && uri.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) || LooksLikeJsonObject(data))
        {
            return DeserializeJsonCore(data, uri);
        }

        LevelDocument? document;
        try
        {
            document = MemoryPackSerializer.Deserialize<LevelDocument>(data);
        }
        catch (MemoryPackSerializationException ex)
        {
            throw new InvalidDataException($"{source} is not a valid MemoryPack level document.", ex);
        }

        return document ?? throw new InvalidDataException($"{source} deserialized to null.");
    }

    private static LevelDocument DeserializeJsonCore(ReadOnlySpan<byte> utf8Json, string? uri)
    {
        string source = uri is null ? "Level JSON payload" : $"Level JSON document '{uri}'";
        if (utf8Json.IsEmpty)
        {
            throw new InvalidDataException($"{source} is empty.");
        }

        // Strip optional UTF-8 BOM (EF BB BF).
        if (utf8Json.Length >= 3 && utf8Json[0] == 0xEF && utf8Json[1] == 0xBB && utf8Json[2] == 0xBF)
        {
            utf8Json = utf8Json.Slice(3);
        }

        try
        {
            LevelDocument? document = JsonSerializer.Deserialize(utf8Json, LevelJsonContext.Default.LevelDocument);
            return document ?? throw new InvalidDataException($"{source} deserialized to null.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{source} is not a valid JSON level document.", ex);
        }
    }

    internal static bool LooksLikeJsonObject(ReadOnlySpan<byte> data)
    {
        int i = 0;
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
        {
            i = 3;
        }

        while (i < data.Length)
        {
            byte b = data[i];
            if (b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
            {
                i++;
                continue;
            }

            // Skip leading JSON // line comments or /* block comments */.
            if (b == (byte)'/' && i + 1 < data.Length)
            {
                if (data[i + 1] == (byte)'/')
                {
                    i += 2;
                    while (i < data.Length && data[i] != (byte)'\n')
                    {
                        i++;
                    }
                    continue;
                }

                if (data[i + 1] == (byte)'*')
                {
                    i += 2;
                    while (i + 1 < data.Length && !(data[i] == (byte)'*' && data[i + 1] == (byte)'/'))
                    {
                        i++;
                    }
                    if (i + 1 < data.Length)
                    {
                        i += 2;
                        continue;
                    }
                    return false;
                }
            }

            return b == (byte)'{';
        }

        return false;
    }

    internal static async Task<(byte[] Buffer, int Length)> ReadToPooledBufferAsync(Stream stream, CancellationToken cancellationToken)
    {
        int capacity = 4096;
        if (stream.CanSeek)
        {
            long remaining = stream.Length - stream.Position;
            if (remaining > Array.MaxLength)
                throw new InvalidDataException("Level document exceeds the maximum supported size.");
            capacity = Math.Max(1, (int)remaining);
        }

        byte[] buffer = ArrayPool<byte>.Shared.Rent(capacity);
        int length = 0;
        try
        {
            while (true)
            {
                if (length == buffer.Length)
                {
                    byte[] grown = ArrayPool<byte>.Shared.Rent(buffer.Length * 2);
                    buffer.AsSpan(0, length).CopyTo(grown);
                    ArrayPool<byte>.Shared.Return(buffer);
                    buffer = grown;
                }

                int read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken).ConfigureAwait(false);
                if (read == 0) break;
                length += read;
            }
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(buffer);
            throw;
        }

        return (buffer, length);
    }
    /// <summary>
    /// Resets <paramref name="world"/> via <see cref="EntityWorld.Reset"/> and reloads the level at <paramref name="uri"/>.
    /// </summary>
    public async Task<LevelInstance> ReloadAsync(EntityWorld world, string uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(world);
        world.Reset();
        return await LoadAsync(world, uri, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Spawns all entities, runs registered entity features and custom component factories, and wires signal connections described by <paramref name="document"/> into <paramref name="world"/>.
    /// </summary>
    public Task<LevelInstance> LoadDocumentAsync(
        EntityWorld world,
        LevelDocument document,
        CancellationToken cancellationToken = default) =>
        LoadDocumentCoreAsync(world, document, uri: null, cancellationToken);

    private async Task<LevelInstance> LoadDocumentCoreAsync(
        EntityWorld world,
        LevelDocument document,
        string? uri,
        CancellationToken cancellationToken,
        LevelLoadPreparation? prepared = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(document);
        if (document.Version != 1)
            throw new NotSupportedException($"Unsupported level schema version {document.Version}. Only version 1 is supported.");

        var idMap = new Dictionary<string, EntityId>(document.Entities.Length, StringComparer.Ordinal);
        var spawnedEntities = new Entity[document.Entities.Length];
        try
        {

            // 1. Spawn entities with local transforms
            for (int i = 0; i < document.Entities.Length; i++)
            {
                LevelEntityDesc desc = document.Entities[i];
                if (string.IsNullOrWhiteSpace(desc.Id))
                    throw new InvalidDataException($"Level '{document.Name}' contains an entity with an empty id at index {i}.");
                if (idMap.ContainsKey(desc.Id))
                    throw new InvalidDataException($"Level '{document.Name}' contains duplicate entity id '{desc.Id}'.");

                string entityName = string.IsNullOrEmpty(desc.Name) ? desc.Id : desc.Name;
                Entity entity;
                if (desc.Transform2D is not null)
                {
                    entity = world.Spawn(entityName, desc.Transform2D.ToTransform2D());
                }
                else if (desc.Transform is not null)
                {
                    entity = world.Spawn(entityName, desc.Transform.ToTransform());
                }
                else
                {
                    entity = world.Spawn(entityName);
                }
                idMap[desc.Id] = entity.Id;
                spawnedEntities[i] = entity;
            }

            // 2. Wire parent-child hierarchy and propagate world matrices before running entity features
            for (int i = 0; i < document.Entities.Length; i++)
            {
                string? parentId = document.Entities[i].Parent;
                if (string.IsNullOrEmpty(parentId)) continue;

                if (!idMap.TryGetValue(parentId, out EntityId resolvedParent))
                    throw new InvalidDataException($"Entity '{document.Entities[i].Id}' references unknown parent '{parentId}'.");

                world.SetParent(spawnedEntities[i].Id, resolvedParent);
            }
            world.PropagateSpatial();

            // 3. Validate and run registered entity features sorted by Order
            ILevelEntityFeature[] sortedFeatures = _features.Count > 0
                ? _features.OrderBy(f => f.Order).ToArray()
                : [];

            for (int i = 0; i < document.Entities.Length; i++)
            {
                LevelEntityDesc desc = document.Entities[i];
                if (!string.IsNullOrEmpty(desc.Model) && !HasFeatureHandling(sortedFeatures, new LevelEntityDesc { Id = desc.Id, Model = desc.Model }))
                {
                    throw new InvalidOperationException(
                        $"Entity '{desc.Id}' specifies model '{desc.Model}', but no ILevelEntityFeature handling Model is registered in LevelLoader.");
                }

                if (desc.Collider is not null && !HasFeatureHandling(sortedFeatures, new LevelEntityDesc { Id = desc.Id, Collider = desc.Collider }))
                {
                    throw new InvalidOperationException(
                        $"Entity '{desc.Id}' specifies a 3D Collider, but no ILevelEntityFeature handling Collider is registered in LevelLoader.");
                }

                if (desc.Collider2D is not null && !HasFeatureHandling(sortedFeatures, new LevelEntityDesc { Id = desc.Id, Collider2D = desc.Collider2D }))
                {
                    throw new InvalidOperationException(
                        $"Entity '{desc.Id}' specifies a 2D Collider2D, but no ILevelEntityFeature handling Collider2D is registered in LevelLoader.");
                }
            }

            if (prepared is not null)
            {
                foreach (var (index, apply) in prepared.Mutations)
                    apply(spawnedEntities[index]);
            }
            else if (sortedFeatures.Length > 0)
            {
                var context = new LevelLoadContext(world, _contentManager, uri);
                for (int f = 0; f < sortedFeatures.Length; f++)
                {
                    ILevelEntityFeature feature = sortedFeatures[f];
                    for (int i = 0; i < document.Entities.Length; i++)
                    {
                        LevelEntityDesc desc = document.Entities[i];
                        if (feature.Handles(desc))
                        {
                            await feature.ApplyAsync(spawnedEntities[i], desc, context, cancellationToken).ConfigureAwait(false);
                        }
                    }
                }
            }

            // 4. Apply custom component factories
            for (int i = 0; i < document.Entities.Length; i++)
            {
                LevelComponentDesc[]? components = document.Entities[i].Components;
                if (components is null || components.Length == 0) continue;

                for (int c = 0; c < components.Length; c++)
                {
                    LevelComponentDesc comp = components[c];
                    if (!_componentFactories.TryGetValue(comp.Type, out var factory))
                        throw new InvalidOperationException($"No ILevelComponentFactory registered for component type '{comp.Type}' on entity '{document.Entities[i].Id}'.");

                    factory.Apply(spawnedEntities[i], comp.Payload);
                }
            }

            // 5. Wire SignalBus connections
            int connectionCount = 0;
            for (int i = 0; i < document.Connections.Length; i++)
            {
                LevelConnectionDesc conn = document.Connections[i];
                if (!idMap.TryGetValue(conn.From, out EntityId fromId))
                    throw new InvalidDataException($"Connection {i} references unknown source entity '{conn.From}'.");
                if (!idMap.TryGetValue(conn.To, out EntityId toId))
                    throw new InvalidDataException($"Connection {i} references unknown target entity '{conn.To}'.");

                world.Signals.Connect(
                    fromId,
                    SignalId.From(conn.Output),
                    toId,
                    SignalId.From(conn.Input),
                    conn.Delay);
                connectionCount++;
            }

            return new LevelInstance(document.Name, document.Version, idMap, connectionCount);
        }
        catch
        {
            bool any = false;
            for (int i = 0; i < spawnedEntities.Length; i++)
            {
                EntityId id = spawnedEntities[i].Id;
                if (id.IsValid && world.IsAlive(id))
                {
                    world.Despawn(id);
                    any = true;
                }
            }

            if (any)
                world.RetireCommands();
            throw;
        }
    }

    private static bool HasFeatureHandling(ILevelEntityFeature[] features, LevelEntityDesc probe)
    {
        for (int i = 0; i < features.Length; i++)
        {
            if (features[i].Handles(probe))
                return true;
        }
        return false;
    }
}
