using System.Buffers;
using System.Diagnostics.CodeAnalysis;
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
    private int _configurationVersion;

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
        {
            throw new ArgumentException("Component factory TypeKey cannot be null or whitespace.", nameof(factory));
        }

        _componentFactories[factory.TypeKey] = factory;
        _configurationVersion++;
        return this;
    }

    /// <summary>
    /// Registers an opt-in <see cref="ILevelEntityFeature"/> handler executed in ascending <see cref="ILevelEntityFeature.Order"/> during level loading.
    /// </summary>
    public LevelLoader UseFeature(ILevelEntityFeature feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        _features.Add(feature);
        _configurationVersion++;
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

    internal async Task PrefetchLevelAsync(string levelUri, CancellationToken cancellationToken)
    {
        var acquired = new List<ILevelContentSource>();
        try
        {
            foreach (IContentProvider provider in _providers)
            {
                if (provider is not ILevelContentSource source)
                {
                    continue;
                }

                await source.PrefetchLevelAsync(levelUri, cancellationToken).ConfigureAwait(false);
                acquired.Add(source);
            }
        }
        catch
        {
            for (int i = acquired.Count - 1; i >= 0; i--)
            {
                acquired[i].ReleaseLevel(levelUri);
            }

            throw;
        }
    }

    internal void ReleaseLevel(string levelUri)
    {
        foreach (IContentProvider provider in _providers)
        {
            if (provider is ILevelContentSource source)
            {
                source.ReleaseLevel(levelUri);
            }
        }
    }

    /// <summary>
    /// Reads, validates and prepares a level and its streaming dependencies without mutating a world.
    /// </summary>
    /// <remarks>Each prepared result is a snapshot and can be committed more than once.</remarks>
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
        {
            throw new InvalidOperationException($"No IContentProvider registered in LevelLoader can handle URI '{uri}'.");
        }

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

        return await PrepareDocumentCoreAsync(document, uri, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Validates and prepares an in-memory level document without mutating a world.
    /// The preparation owns a snapshot of the document and can be committed more than once.
    /// </summary>
    public Task<LevelLoadPreparation> PrepareDocumentAsync(
        LevelDocument document,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        byte[] snapshot = MemoryPackSerializer.Serialize(document);
        LevelDocument copy = MemoryPackSerializer.Deserialize<LevelDocument>(snapshot)
            ?? throw new InvalidDataException("Level document snapshot deserialized to null.");
        return PrepareDocumentCoreAsync(copy, uri: null, cancellationToken);
    }

    private async Task<LevelLoadPreparation> PrepareDocumentCoreAsync(
        LevelDocument document,
        string? uri,
        CancellationToken cancellationToken)
    {
        int configurationVersion = _configurationVersion;
        ValidateDocument(document);
        var result = new LevelLoadPreparation(this, configurationVersion, document, uri);
        ILevelEntityFeature[] sortedFeatures = GetSortedFeatures();
        for (int f = 0; f < sortedFeatures.Length; f++)
        {
            ILevelEntityFeature feature = sortedFeatures[f];
            IStreamingLevelFeature? streaming = feature as IStreamingLevelFeature;
            IStreamingLevelResourceFeature? resourceFeature = feature as IStreamingLevelResourceFeature;
            if (streaming is null && resourceFeature is null)
            {
                continue;
            }

            for (int i = 0; i < document.Entities.Length; i++)
            {
                LevelEntityDesc desc = document.Entities[i];
                if (!feature.Handles(desc))
                {
                    continue;
                }

                cancellationToken.ThrowIfCancellationRequested();
                LevelFeatureMutation mutation;
                if (resourceFeature is not null)
                {
                    mutation = await resourceFeature.PrepareWithOwnershipAsync(desc, _contentManager, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    Action<Entity> apply = await streaming!.PrepareAsync(desc, _contentManager, cancellationToken).ConfigureAwait(false);
                    ArgumentNullException.ThrowIfNull(apply);
                    mutation = new LevelFeatureMutation(entity =>
                    {
                        apply(entity);
                        return null;
                    });
                }
                ArgumentNullException.ThrowIfNull(mutation);
                result.Mutations.Add((f, i, mutation));
            }
        }

        if (configurationVersion != _configurationVersion)
        {
            throw new InvalidOperationException("LevelLoader configuration changed during level preparation.");
        }

        return result;
    }

    internal async Task<LevelLoadPreparation> PrepareStreamAsync(string uri, CancellationToken cancellationToken)
    {
        LevelLoadPreparation result = await PrepareAsync(uri, cancellationToken).ConfigureAwait(false);
        ILevelEntityFeature[] sortedFeatures = GetSortedFeatures();
        for (int i = 0; i < sortedFeatures.Length; i++)
        {
            if (sortedFeatures[i] is not (IStreamingLevelFeature or IStreamingLevelResourceFeature) &&
                result.Document.Entities.Any(sortedFeatures[i].Handles))
            {
                throw new NotSupportedException($"Streaming requires {nameof(IStreamingLevelFeature)} for {sortedFeatures[i].GetType().Name}.");
            }
        }
        return result;
    }

    internal LevelInstance CommitStream(EntityWorld world, LevelLoadPreparation prepared, CancellationToken cancellationToken)
    {
        return CommitPrepared(world, prepared, cancellationToken);
    }

    /// <summary>
    /// Applies a prepared level synchronously at the world's owning mutation boundary.
    /// Preparation may be reused to create multiple instances.
    /// </summary>
    [Aibou.Core.Diagnostics.WorldMutation]
    public LevelInstance CommitPrepared(
        EntityWorld world,
        LevelLoadPreparation preparation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(preparation);
        ValidatePreparation(preparation);
        cancellationToken.ThrowIfCancellationRequested();

        ILevelEntityFeature[] features = GetSortedFeatures();
        for (int i = 0; i < features.Length; i++)
        {
            if (features[i] is not (IStreamingLevelFeature or IStreamingLevelResourceFeature) &&
                preparation.Document.Entities.Any(features[i].Handles))
            {
                throw new NotSupportedException($"Synchronous prepared commits require {nameof(IStreamingLevelFeature)} for {features[i].GetType().Name}.");
            }
        }

        Task<LevelInstance> result = LoadDocumentCoreAsync(world, preparation.Document, preparation.Uri, cancellationToken, preparation);
        if (!result.IsCompleted)
        {
            throw new InvalidOperationException("Prepared level commits must complete synchronously.");
        }

        return result.GetAwaiter().GetResult();
    }

    /// <summary>
    /// Queues a prepared level commit for the next <see cref="EntityWorld"/> command boundary.
    /// </summary>
    /// <remarks>
    /// Cancellation or world reset before execution prevents mutation and cancels the returned task.
    /// Once the command begins, commit is atomic and completes even if the token is subsequently canceled.
    /// Use this API for prefab, editor, procedural, import and reload workflows that prepare away from the world thread.
    /// </remarks>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "The queued command must complete its task with commit failures rather than faulting the world command pump.")]
    public Task<LevelInstance> CommitQueuedAsync(
        EntityWorld world,
        LevelLoadPreparation preparation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(preparation);
        ValidatePreparation(preparation);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<LevelInstance>(cancellationToken);
        }

        var completion = new TaskCompletionSource<LevelInstance>(TaskCreationOptions.RunContinuationsAsynchronously);
        var commitGate = new object();
        bool commitStarted = false;
        CancellationTokenRegistration registration = cancellationToken.Register(() =>
        {
            lock (commitGate)
            {
                if (!commitStarted)
                {
                    completion.TrySetCanceled(cancellationToken);
                }
            }
        });
        try
        {
            world.EnqueueCommand(
                target =>
                {
                    lock (commitGate)
                    {
                        if (completion.Task.IsCompleted)
                        {
                            return;
                        }

                        if (cancellationToken.IsCancellationRequested)
                        {
                            completion.TrySetCanceled(cancellationToken);
                            return;
                        }
                        commitStarted = true;
                    }

                    try
                    {
                        completion.TrySetResult(CommitPrepared(target, preparation));
                    }
                    catch (Exception ex)
                    {
                        completion.TrySetException(ex);
                    }
                },
                () =>
                {
                    lock (commitGate)
                    {
                        if (!commitStarted)
                        {
                            completion.TrySetCanceled(new CancellationToken(canceled: true));
                        }
                    }
                });
        }
        catch (ObjectDisposedException ex)
        {
            lock (commitGate)
            {
                if (!commitStarted)
                {
                    completion.TrySetException(ex);
                }
            }
        }

        return AwaitCommitAsync(completion.Task, registration);
    }

    private static async Task<LevelInstance> AwaitCommitAsync(Task<LevelInstance> commit, CancellationTokenRegistration registration)
    {
        using (registration)
        {
            return await commit.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Defers destruction of every entity owned by <paramref name="instance"/> to the world's normal retirement boundary.
    /// Call at the owning world mutation boundary; component and entity reclamation is not forced during a tick.
    /// </summary>
    [Aibou.Core.Diagnostics.WorldMutation, Aibou.Core.Diagnostics.FrameThreadOnly]
    public static void Retire(EntityWorld world, LevelInstance instance)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(instance);
        try
        {
            instance.ReleaseResources();
        }
        finally
        {
            foreach (EntityId id in instance.Entities.Values)
            {
                if (world.IsAlive(id))
                {
                    world.Despawn(id);
                }
            }
        }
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
        ValidatePreparation(preparation);
        return LoadDocumentCoreAsync(world, preparation.Document, preparation.Uri, cancellationToken, preparation);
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
        {
            throw new InvalidDataException($"{source} is empty.");
        }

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
            {
                throw new InvalidDataException("Level document exceeds the maximum supported size.");
            }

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
                    if (buffer.Length >= Array.MaxLength)
                    {
                        throw new InvalidDataException("Level document exceeds the maximum supported size.");
                    }

                    int newCapacity = buffer.Length > Array.MaxLength / 2
                        ? Array.MaxLength
                        : checked(buffer.Length * 2);
                    byte[] grown = ArrayPool<byte>.Shared.Rent(newCapacity);
                    buffer.AsSpan(0, length).CopyTo(grown);
                    ArrayPool<byte>.Shared.Return(buffer);
                    buffer = grown;
                }

                int read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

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
    public async Task<LevelInstance> LoadDocumentAsync(
        EntityWorld world,
        LevelDocument document,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(document);
        LevelLoadPreparation preparation = await PrepareDocumentAsync(document, cancellationToken).ConfigureAwait(false);
        return await CommitAsync(world, preparation, cancellationToken).ConfigureAwait(false);
    }

    [Aibou.Core.Diagnostics.WorldMutation]
    private async Task<LevelInstance> LoadDocumentCoreAsync(
        EntityWorld world,
        LevelDocument document,
        string? uri,
        CancellationToken cancellationToken,
        LevelLoadPreparation? prepared = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(document);
        cancellationToken.ThrowIfCancellationRequested();
        ValidateDocument(document);

        var idMap = new Dictionary<string, EntityId>(document.Entities.Length, StringComparer.Ordinal);
        var spawnedEntities = new Entity[document.Entities.Length];
        var resourceReleases = new List<Action>();
        try
        {

            // 1. Spawn entities with local transforms
            for (int i = 0; i < document.Entities.Length; i++)
            {
                LevelEntityDesc desc = document.Entities[i];
                if (string.IsNullOrWhiteSpace(desc.Id))
                {
                    throw new InvalidDataException($"Level '{document.Name}' contains an entity with an empty id at index {i}.");
                }

                if (idMap.ContainsKey(desc.Id))
                {
                    throw new InvalidDataException($"Level '{document.Name}' contains duplicate entity id '{desc.Id}'.");
                }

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
                if (string.IsNullOrEmpty(parentId))
                {
                    continue;
                }

                if (!idMap.TryGetValue(parentId, out EntityId resolvedParent))
                {
                    throw new InvalidDataException($"Entity '{document.Entities[i].Id}' references unknown parent '{parentId}'.");
                }

                world.SetParent(spawnedEntities[i].Id, resolvedParent);
            }
            world.PropagateSpatial();

            // 3. Run registered entity features sorted by Order
            ILevelEntityFeature[] sortedFeatures = GetSortedFeatures();

            if (sortedFeatures.Length > 0)
            {
                var context = new LevelLoadContext(world, _contentManager, uri, resourceReleases.Add);
                for (int f = 0; f < sortedFeatures.Length; f++)
                {
                    ILevelEntityFeature feature = sortedFeatures[f];
                    bool hasPreparedMutations = false;
                    if (prepared is not null)
                    {
                        foreach (var mutation in prepared.Mutations)
                        {
                            if (mutation.FeatureIndex != f)
                            {
                                continue;
                            }

                            Action? release = mutation.Mutation.Apply(spawnedEntities[mutation.EntityIndex]);
                            if (release is not null)
                            {
                                resourceReleases.Add(release);
                            }

                            hasPreparedMutations = true;
                        }
                    }

                    if (hasPreparedMutations)
                    {
                        continue;
                    }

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
                if (components is null || components.Length == 0)
                {
                    continue;
                }

                for (int c = 0; c < components.Length; c++)
                {
                    LevelComponentDesc comp = components[c];
                    if (!_componentFactories.TryGetValue(comp.Type, out var factory))
                    {
                        throw new InvalidOperationException($"No ILevelComponentFactory registered for component type '{comp.Type}' on entity '{document.Entities[i].Id}'.");
                    }

                    factory.Apply(spawnedEntities[i], comp.Payload);
                }
            }

            // 5. Wire SignalBus connections
            int connectionCount = 0;
            for (int i = 0; i < document.Connections.Length; i++)
            {
                LevelConnectionDesc conn = document.Connections[i];
                if (!idMap.TryGetValue(conn.From, out EntityId fromId))
                {
                    throw new InvalidDataException($"Connection {i} references unknown source entity '{conn.From}'.");
                }

                if (!idMap.TryGetValue(conn.To, out EntityId toId))
                {
                    throw new InvalidDataException($"Connection {i} references unknown target entity '{conn.To}'.");
                }

                world.Signals.Connect(
                    fromId,
                    SignalId.From(conn.Output),
                    toId,
                    SignalId.From(conn.Input),
                    conn.Delay);
                connectionCount++;
            }

            var instance = new LevelInstance(document.Name, document.Version, idMap, connectionCount, resourceReleases);
            instance.AttachToWorld(world);
            return instance;
        }
        catch (Exception commitError)
        {
            Exception? releaseError = ReleaseResourceActions(resourceReleases);
            for (int i = 0; i < spawnedEntities.Length; i++)
            {
                EntityId id = spawnedEntities[i].Id;
                if (id.IsValid && world.IsAlive(id))
                {
                    world.Despawn(id);
                }
            }
            if (releaseError is not null)
            {
                throw new AggregateException("Level commit failed and owned resource rollback also failed.", commitError, releaseError);
            }

            throw;
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Rollback must release every acquired resource before returning the original commit failure.")]
    private static AggregateException? ReleaseResourceActions(List<Action> resourceReleases)
    {
        List<Exception>? errors = null;
        for (int i = resourceReleases.Count - 1; i >= 0; i--)
        {
            try
            {
                resourceReleases[i]();
            }
            catch (Exception ex)
            {
                errors ??= [];
                errors.Add(ex);
            }
        }

        return errors is null ? null : new AggregateException(errors);
    }

    private ILevelEntityFeature[] GetSortedFeatures() =>
        _features.Count > 0 ? _features.OrderBy(static feature => feature.Order).ToArray() : [];

    private void ValidatePreparation(LevelLoadPreparation preparation)
    {
        if (!ReferenceEquals(preparation.Owner, this))
        {
            throw new ArgumentException("The level preparation was created by a different LevelLoader.", nameof(preparation));
        }

        if (preparation.ConfigurationVersion != _configurationVersion)
        {
            throw new InvalidOperationException("LevelLoader configuration changed after level preparation.");
        }
    }

    private void ValidateDocument(LevelDocument document)
    {
        if (document.Version != 1)
        {
            throw new NotSupportedException($"Unsupported level schema version {document.Version}. Only version 1 is supported.");
        }

        if (document.Entities is null)
        {
            throw new InvalidDataException($"Level '{document.Name}' has a null entity list.");
        }

        if (document.Connections is null)
        {
            throw new InvalidDataException($"Level '{document.Name}' has a null connection list.");
        }

        var entityIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < document.Entities.Length; i++)
        {
            LevelEntityDesc? entity = document.Entities[i];
            if (entity is null || string.IsNullOrWhiteSpace(entity.Id))
            {
                throw new InvalidDataException($"Level '{document.Name}' contains an entity with an empty id at index {i}.");
            }

            if (!entityIds.Add(entity.Id))
            {
                throw new InvalidDataException($"Level '{document.Name}' contains duplicate entity id '{entity.Id}'.");
            }

            if (entity.Components is null)
            {
                continue;
            }

            foreach (LevelComponentDesc? component in entity.Components)
            {
                if (component is null || string.IsNullOrWhiteSpace(component.Type))
                {
                    throw new InvalidDataException($"Entity '{entity.Id}' contains a component with an empty type.");
                }

                if (!_componentFactories.ContainsKey(component.Type))
                {
                    throw new InvalidOperationException($"No ILevelComponentFactory registered for component type '{component.Type}' on entity '{entity.Id}'.");
                }
            }
        }

        var parentById = new Dictionary<string, string?>(document.Entities.Length, StringComparer.Ordinal);
        for (int i = 0; i < document.Entities.Length; i++)
        {
            LevelEntityDesc entity = document.Entities[i];
            parentById.Add(entity.Id, entity.Parent);
            if (!string.IsNullOrEmpty(entity.Parent) && !entityIds.Contains(entity.Parent))
            {
                throw new InvalidDataException($"Entity '{entity.Id}' references unknown parent '{entity.Parent}'.");
            }
        }

        var resolvedHierarchy = new HashSet<string>(StringComparer.Ordinal);
        foreach (string startId in entityIds)
        {
            var path = new HashSet<string>(StringComparer.Ordinal);
            string currentId = startId;
            while (!resolvedHierarchy.Contains(currentId))
            {
                if (!path.Add(currentId))
                {
                    throw new InvalidDataException($"Level '{document.Name}' contains a parent cycle at entity '{currentId}'.");
                }

                if (!parentById.TryGetValue(currentId, out string? parentId) || string.IsNullOrEmpty(parentId))
                {
                    break;
                }

                currentId = parentId;
            }

            resolvedHierarchy.UnionWith(path);
        }

        for (int i = 0; i < document.Connections.Length; i++)
        {
            LevelConnectionDesc? connection = document.Connections[i];
            if (connection is null ||
                string.IsNullOrWhiteSpace(connection.From) ||
                string.IsNullOrWhiteSpace(connection.To) ||
                string.IsNullOrWhiteSpace(connection.Output) ||
                string.IsNullOrWhiteSpace(connection.Input))
            {
                throw new InvalidDataException($"Level '{document.Name}' contains an invalid signal connection at index {i}.");
            }
            if (!entityIds.Contains(connection.From))
            {
                throw new InvalidDataException($"Connection {i} references unknown source entity '{connection.From}'.");
            }

            if (!entityIds.Contains(connection.To))
            {
                throw new InvalidDataException($"Connection {i} references unknown target entity '{connection.To}'.");
            }
        }

        ILevelEntityFeature[] features = GetSortedFeatures();
        foreach (LevelEntityDesc entity in document.Entities)
        {
            if (!string.IsNullOrEmpty(entity.Model) &&
                !HasFeatureHandling(features, new LevelEntityDesc { Id = entity.Id, Model = entity.Model }))
            {
                throw new InvalidOperationException(
                    $"Entity '{entity.Id}' specifies model '{entity.Model}', but no ILevelEntityFeature handling Model is registered in LevelLoader.");
            }
            if (entity.Collider is not null &&
                !HasFeatureHandling(features, new LevelEntityDesc { Id = entity.Id, Collider = entity.Collider }))
            {
                throw new InvalidOperationException(
                    $"Entity '{entity.Id}' specifies a 3D Collider, but no ILevelEntityFeature handling Collider is registered in LevelLoader.");
            }
            if (entity.Collider2D is not null &&
                !HasFeatureHandling(features, new LevelEntityDesc { Id = entity.Id, Collider2D = entity.Collider2D }))
            {
                throw new InvalidOperationException(
                    $"Entity '{entity.Id}' specifies a 2D Collider2D, but no ILevelEntityFeature handling Collider2D is registered in LevelLoader.");
            }
        }
    }

    private static bool HasFeatureHandling(ILevelEntityFeature[] features, LevelEntityDesc probe)
    {
        for (int i = 0; i < features.Length; i++)
        {
            if (features[i].Handles(probe))
            {
                return true;
            }
        }
        return false;
    }
}
