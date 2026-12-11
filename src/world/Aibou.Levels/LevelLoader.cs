using System.Buffers;
using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Physics;
using Aibou.World;
using Aibou.World.Components;
using MemoryPack;

namespace Aibou.Levels;

/// <summary>
/// Loads schema version 1 binary MemoryPack level documents (<c>.aiboulvl</c>) from <see cref="IContentProvider"/> streams into an <see cref="EntityWorld"/>,
/// spawning entities, binding models and entity-owned 3D colliders, invoking registered <see cref="ILevelComponentFactory"/> handlers,
/// and wiring <see cref="SignalBus"/> connections.
/// </summary>
public sealed class LevelLoader
{
    private readonly List<IContentProvider> _providers = [];
    private readonly IContentManager? _contentManager;
    private readonly Dictionary<string, ILevelComponentFactory> _componentFactories = new(StringComparer.OrdinalIgnoreCase);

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
    /// Reads a binary MemoryPack level document (<c>.aiboulvl</c>) from the registered <see cref="IContentProvider"/> chain and populates <paramref name="world"/>.
    /// </summary>
    /// <remarks>
    /// The document bytes are read exclusively through <see cref="IContentProvider.OpenReadAsync"/>, so loading works identically on desktop and <c>browser-wasm</c> hosts.
    /// </remarks>
    public async Task<LevelInstance> LoadAsync(EntityWorld world, string uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(world);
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

        return await LoadDocumentAsync(world, document, cancellationToken).ConfigureAwait(false);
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
    /// Deserializes a <see cref="LevelDocument"/> from binary MemoryPack <c>.aiboulvl</c> level bytes.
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

    private static async Task<(byte[] Buffer, int Length)> ReadToPooledBufferAsync(Stream stream, CancellationToken cancellationToken)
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
    /// Spawns all entities, models, colliders, custom components, and signal connections described by <paramref name="document"/> into <paramref name="world"/>.
    /// </summary>
    public async Task<LevelInstance> LoadDocumentAsync(
        EntityWorld world,
        LevelDocument document,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(document);
        if (document.Version != 1)
            throw new NotSupportedException($"Unsupported level schema version {document.Version}. Only version 1 is supported.");

        var idMap = new Dictionary<string, EntityId>(document.Entities.Length, StringComparer.Ordinal);
        var spawnedEntities = new Entity[document.Entities.Length];
        var modelHandles = new AssetHandle<AibouModel>[document.Entities.Length];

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

        // 2. Wire parent-child hierarchy and propagate world matrices before creating colliders
        for (int i = 0; i < document.Entities.Length; i++)
        {
            string? parentId = document.Entities[i].Parent;
            if (string.IsNullOrEmpty(parentId)) continue;

            if (!idMap.TryGetValue(parentId, out EntityId resolvedParent))
                throw new InvalidDataException($"Entity '{document.Entities[i].Id}' references unknown parent '{parentId}'.");

            world.SetParent(spawnedEntities[i].Id, resolvedParent);
        }
        world.PropagateSpatial();

        // 3. Load and attach models
        for (int i = 0; i < document.Entities.Length; i++)
        {
            string? modelUri = document.Entities[i].Model;
            if (string.IsNullOrEmpty(modelUri)) continue;

            if (_contentManager is null)
                throw new InvalidOperationException($"Entity '{document.Entities[i].Id}' specifies model '{modelUri}', but no IContentManager was provided to LevelLoader.");

            AssetHandle<AibouModel> handle = await _contentManager.LoadModelAsync(modelUri, cancellationToken).ConfigureAwait(false);
            modelHandles[i] = handle;
            spawnedEntities[i].Set(RenderModelData.Create(handle));
        }

        // 4. Attach entity-owned 3D and 2D colliders
        for (int i = 0; i < document.Entities.Length; i++)
        {
            LevelColliderDesc? collider = document.Entities[i].Collider;
            if (collider is not null)
            {
                await AttachColliderAsync(spawnedEntities[i], collider, modelHandles[i], cancellationToken).ConfigureAwait(false);
            }

            LevelCollider2DDesc? collider2D = document.Entities[i].Collider2D;
            if (collider2D is not null)
            {
                AttachCollider2D(spawnedEntities[i], collider2D);
            }
        }

        // 5. Apply custom component factories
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

        // 6. Wire SignalBus connections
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

    private async Task AttachColliderAsync(
        Entity entity,
        LevelColliderDesc collider,
        AssetHandle<AibouModel> entityModelHandle,
        CancellationToken cancellationToken)
    {
        string kind = collider.Kind?.Trim() ?? "box";
        if (string.Equals(kind, "mesh", StringComparison.OrdinalIgnoreCase))
        {
            if (_contentManager is null)
                throw new InvalidOperationException("Mesh colliders require an IContentManager in LevelLoader.");

            AssetHandle<AibouModel> meshModelHandle = entityModelHandle;
            if (!string.IsNullOrEmpty(collider.Mesh))
            {
                meshModelHandle = await _contentManager.LoadModelAsync(collider.Mesh, cancellationToken).ConfigureAwait(false);
            }

            if (!meshModelHandle.IsValid || !_contentManager.TryGetModel(meshModelHandle, out AibouModel? model) || model is null)
                throw new InvalidOperationException($"Mesh collider on entity '{entity.World.GetName(entity.Id)}' has no valid model geometry.");

            ExtractCombinedMeshGeometry(model, _contentManager, out Vector3[] vertices, out uint[] indices);
            if (vertices.Length == 0 || indices.Length < 3)
                throw new InvalidOperationException($"Mesh collider on entity '{entity.World.GetName(entity.Id)}' produced empty triangle geometry.");

            entity.AddMeshCollider3D(vertices, indices, collider.Friction, collider.Restitution);
            return;
        }

        ColliderShape3D shape = ParseShape(kind, collider.Extents);
        BodyMotionType motion = ParseMotionType(collider.Motion);

        var bodyDesc = new RigidBody3DDesc(
            Shape: shape,
            MotionType: motion,
            Position: Vector3.Zero,
            Rotation: Quaternion.Identity,
            Restitution: collider.Restitution,
            Friction: collider.Friction,
            IsSensor: collider.Sensor,
            UseCcd: collider.UseCcd,
            Layer: collider.Layer,
            UserData: 0,
            GravityFactor: 1.0f,
            Mass: collider.Mass);

        entity.AddRigidBody3D(in bodyDesc);
    }

    private static void AttachCollider2D(Entity entity, LevelCollider2DDesc collider)
    {
        string kind = collider.Kind?.Trim() ?? "box";
        ColliderShape2D shape = ParseShape2D(kind, collider.Extents);
        BodyMotionType motion = ParseMotionType(collider.Motion);

        var bodyDesc = new RigidBody2DDesc(
            Shape: shape,
            MotionType: motion,
            Position: Vector2.Zero,
            AngleRadians: 0f,
            Density: collider.Density > 0f ? collider.Density : 1.0f,
            Friction: collider.Friction,
            Restitution: collider.Restitution,
            IsSensor: collider.Sensor,
            Layer: collider.Layer,
            GravityScale: collider.GravityScale,
            FixedRotation: collider.FixedRotation,
            IsBullet: collider.Bullet,
            UserData: 0);

        entity.AddRigidBody2D(in bodyDesc);
    }

    private static ColliderShape2D ParseShape2D(string kind, Vector2 extents)
    {
        if (string.Equals(kind, "circle", StringComparison.OrdinalIgnoreCase))
        {
            return ColliderShape2D.Circle(extents.X > 0f ? extents.X : 0.5f);
        }

        if (string.Equals(kind, "capsule", StringComparison.OrdinalIgnoreCase))
        {
            float radius = extents.X > 0f ? extents.X : 0.35f;
            float halfHeight = extents.Y > 0f ? extents.Y : 0.5f;
            return ColliderShape2D.Capsule(halfHeight, radius);
        }

        Vector2 halfExtents = new(
            extents.X > 0f ? extents.X : 0.5f,
            extents.Y > 0f ? extents.Y : 0.5f);
        return ColliderShape2D.Box(halfExtents);
    }

    private static ColliderShape3D ParseShape(string kind, Vector3 extents)
    {
        if (string.Equals(kind, "sphere", StringComparison.OrdinalIgnoreCase))
        {
            return ColliderShape3D.Sphere(extents.X > 0f ? extents.X : 0.5f);
        }

        if (string.Equals(kind, "capsule", StringComparison.OrdinalIgnoreCase))
        {
            float radius = extents.X > 0f ? extents.X : 0.35f;
            float halfHeight = extents.Y > 0f ? extents.Y : 0.5f;
            return ColliderShape3D.Capsule(radius, halfHeight);
        }

        Vector3 halfExtents = new(
            extents.X > 0f ? extents.X : 0.5f,
            extents.Y > 0f ? extents.Y : 0.5f,
            extents.Z > 0f ? extents.Z : 0.5f);
        return ColliderShape3D.Box(halfExtents);
    }
    private static BodyMotionType ParseMotionType(string? motion)
    {
        if (string.Equals(motion, "dynamic", StringComparison.OrdinalIgnoreCase))
            return BodyMotionType.Dynamic;
        if (string.Equals(motion, "kinematic", StringComparison.OrdinalIgnoreCase))
            return BodyMotionType.Kinematic;
        return BodyMotionType.Static;
    }

    private static void ExtractCombinedMeshGeometry(
        AibouModel model,
        IContentManager contentManager,
        out Vector3[] vertices,
        out uint[] indices)
    {
        int totalVerts = 0;
        int totalIndices = 0;
        for (int m = 0; m < model.Meshes.Length; m++)
        {
            if (contentManager.TryGetMesh(model.Meshes[m], out AibouMesh? mesh) && mesh is not null)
            {
                totalVerts += mesh.Vertices.Length;
                totalIndices += mesh.Indices.Length;
            }
        }

        vertices = new Vector3[totalVerts];
        indices = new uint[totalIndices];
        int vOffset = 0;
        int iOffset = 0;

        for (int m = 0; m < model.Meshes.Length; m++)
        {
            if (!contentManager.TryGetMesh(model.Meshes[m], out AibouMesh? mesh) || mesh is null)
                continue;

            uint baseVertex = (uint)vOffset;
            for (int v = 0; v < mesh.Vertices.Length; v++)
            {
                vertices[vOffset++] = mesh.Vertices[v].Position;
            }

            for (int idx = 0; idx < mesh.Indices.Length; idx++)
            {
                indices[iOffset++] = mesh.Indices[idx] + baseVertex;
            }
        }
    }
}
