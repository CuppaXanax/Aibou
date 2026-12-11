using System.Numerics;
using System.Text.Json;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Physics;
using Aibou.World;
using Aibou.World.Components;

namespace Aibou.Levels;

/// <summary>
/// Loads schema version 1 level JSON documents from <see cref="IContentProvider"/> streams into an <see cref="EntityWorld"/>,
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
    /// Registers an explicit, reflection-free component factory for level JSON <c>components</c> entries.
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
    /// Reads a level JSON document from the registered <see cref="IContentProvider"/> chain and populates <paramref name="world"/>.
    /// </summary>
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

        await using Stream stream = await provider.OpenReadAsync(uri, cancellationToken).ConfigureAwait(false);
        LevelDocument document = await JsonSerializer.DeserializeAsync(
            stream,
            LevelJsonContext.Default.LevelDocument,
            cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException($"Level document '{uri}' deserialized to null.");

        return await LoadDocumentAsync(world, document, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Deserializes a level JSON document from raw UTF-8 bytes and populates <paramref name="world"/>.
    /// </summary>
    public Task<LevelInstance> LoadFromBytesAsync(
        EntityWorld world,
        ReadOnlySpan<byte> utf8Json,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(world);

        LevelDocument document = JsonSerializer.Deserialize(utf8Json, LevelJsonContext.Default.LevelDocument)
            ?? throw new InvalidDataException("Level JSON payload deserialized to null.");

        return LoadDocumentAsync(world, document, cancellationToken);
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

            Transform transform = desc.Transform?.ToTransform() ?? Transform.Identity;
            Entity entity = world.Spawn(string.IsNullOrEmpty(desc.Name) ? desc.Id : desc.Name, transform);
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

            world.Transforms.SetParent(spawnedEntities[i].Id, resolvedParent);
        }
        world.Transforms.PropagateWorldMatrices();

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

        // 4. Attach entity-owned 3D colliders
        for (int i = 0; i < document.Entities.Length; i++)
        {
            LevelColliderDesc? collider = document.Entities[i].Collider;
            if (collider is null) continue;

            await AttachColliderAsync(spawnedEntities[i], collider, modelHandles[i], cancellationToken).ConfigureAwait(false);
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

                factory.Apply(spawnedEntities[i], comp.Data);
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

    private static ColliderShape3D ParseShape(string kind, float[]? extents)
    {
        if (string.Equals(kind, "sphere", StringComparison.OrdinalIgnoreCase))
        {
            float radius = extents is { Length: >= 1 } ? extents[0] : 0.5f;
            return ColliderShape3D.Sphere(radius);
        }

        if (string.Equals(kind, "capsule", StringComparison.OrdinalIgnoreCase))
        {
            float radius = extents is { Length: >= 1 } ? extents[0] : 0.35f;
            float halfHeight = extents is { Length: >= 2 } ? extents[1] : 0.5f;
            return ColliderShape3D.Capsule(radius, halfHeight);
        }

        Vector3 halfExtents = extents is { Length: >= 3 }
            ? new Vector3(extents[0], extents[1], extents[2])
            : new Vector3(0.5f, 0.5f, 0.5f);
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
