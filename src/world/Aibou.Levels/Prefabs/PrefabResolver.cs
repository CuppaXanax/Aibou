using System.Buffers;
using System.Numerics;
using Aibou.Content;
using Aibou.Core.Math;
using Aibou.World;

namespace Aibou.Levels.Prefabs;

/// <summary>
/// Resolves <see cref="PrefabDocument"/> inheritance chains (<see cref="PrefabDocument.BasePrefabUri"/>) with cycle detection
/// into flattened <see cref="LevelDocument"/> instances and spawns them into an <see cref="EntityWorld"/> via <see cref="LevelLoader"/>.
/// </summary>
public sealed class PrefabResolver
{
    private readonly List<IContentProvider> _providers = [];
    private readonly LevelLoader _levelLoader;

    /// <summary>
    /// Initializes a new instance of the <see cref="PrefabResolver"/> class with a single <see cref="IContentProvider"/>.
    /// </summary>
    /// <param name="contentProvider">The content provider used to read prefab documents.</param>
    /// <param name="levelLoader">The level loader used to instantiate resolved prefab documents.</param>
    public PrefabResolver(IContentProvider contentProvider, LevelLoader levelLoader)
    {
        ArgumentNullException.ThrowIfNull(contentProvider);
        ArgumentNullException.ThrowIfNull(levelLoader);
        _providers.Add(contentProvider);
        _levelLoader = levelLoader;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PrefabResolver"/> class with multiple <see cref="IContentProvider"/> instances.
    /// </summary>
    /// <param name="contentProviders">The content providers searched in order when reading prefab documents.</param>
    /// <param name="levelLoader">The level loader used to instantiate resolved prefab documents.</param>
    public PrefabResolver(IEnumerable<IContentProvider> contentProviders, LevelLoader levelLoader)
    {
        ArgumentNullException.ThrowIfNull(contentProviders);
        ArgumentNullException.ThrowIfNull(levelLoader);
        _providers.AddRange(contentProviders);
        _levelLoader = levelLoader;
    }

    /// <summary>
    /// Reads and deserializes a single <see cref="PrefabDocument"/> from the configured <see cref="IContentProvider"/> chain without resolving its base chain.
    /// </summary>
    /// <param name="uri">The prefab asset URI.</param>
    /// <param name="cancellationToken">A token to observe while awaiting I/O.</param>
    /// <returns>The deserialized <see cref="PrefabDocument"/>.</returns>
    public async Task<PrefabDocument> LoadDocumentAsync(string uri, CancellationToken cancellationToken = default)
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
            throw new InvalidOperationException($"No IContentProvider registered in PrefabResolver can handle URI '{uri}'.");
        }

        await using Stream stream = await provider.OpenReadAsync(uri, cancellationToken).ConfigureAwait(false);
        (byte[] buffer, int length) = await LevelLoader.ReadToPooledBufferAsync(stream, cancellationToken).ConfigureAwait(false);
        try
        {
            return PrefabSerializer.DeserializeCore(buffer.AsSpan(0, length), uri);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Resolves the prefab at <paramref name="uri"/> and all inherited <see cref="PrefabDocument.BasePrefabUri"/> ancestors into a flattened <see cref="LevelDocument"/>.
    /// </summary>
    /// <param name="uri">The leaf prefab or prefab variant URI.</param>
    /// <param name="cancellationToken">A token to observe while awaiting I/O.</param>
    /// <returns>A flattened <see cref="LevelDocument"/> containing all merged entities, overrides, and connections.</returns>
    /// <exception cref="InvalidDataException">A circular <see cref="PrefabDocument.BasePrefabUri"/> chain, unsupported schema version, or invalid override target is encountered.</exception>
    public async Task<LevelDocument> ResolveAsync(string uri, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var chain = new List<PrefabDocument>();
        string? currentUri = uri;

        while (!string.IsNullOrWhiteSpace(currentUri))
        {
            if (!visited.Add(currentUri))
            {
                throw new InvalidDataException($"Circular prefab inheritance detected involving '{currentUri}'.");
            }

            PrefabDocument doc = await LoadDocumentAsync(currentUri, cancellationToken).ConfigureAwait(false);
            if (doc.Version != 1)
            {
                throw new InvalidDataException($"Unsupported prefab document schema version {doc.Version} in '{currentUri}'; expected version 1.");
            }

            chain.Add(doc);
            currentUri = doc.BasePrefabUri;
        }

        // Apply from root base prefab down to the leaf variant.
        var entities = new List<LevelEntityDesc>();
        var entityIndexById = new Dictionary<string, int>(StringComparer.Ordinal);
        var connections = new List<LevelConnectionDesc>();

        for (int c = chain.Count - 1; c >= 0; c--)
        {
            PrefabDocument layer = chain[c];

            if (layer.Entities is not null)
            {
                for (int i = 0; i < layer.Entities.Length; i++)
                {
                    LevelEntityDesc cloned = CloneEntity(layer.Entities[i]);
                    if (string.IsNullOrWhiteSpace(cloned.Id))
                    {
                        throw new InvalidDataException($"Prefab '{layer.Name}' contains an entity with an empty id at index {i}.");
                    }

                    if (entityIndexById.TryGetValue(cloned.Id, out int existingIndex))
                    {
                        entities[existingIndex] = cloned;
                    }
                    else
                    {
                        entityIndexById[cloned.Id] = entities.Count;
                        entities.Add(cloned);
                    }
                }
            }

            HashSet<string>? removedIds = null;
            if (layer.Overrides is not null && layer.Overrides.Length > 0)
            {
                for (int i = 0; i < layer.Overrides.Length; i++)
                {
                    PrefabPropertyOverride ov = layer.Overrides[i];
                    if (string.IsNullOrWhiteSpace(ov.EntityId))
                    {
                        throw new InvalidDataException($"Prefab '{layer.Name}' contains an override with an empty EntityId at index {i}.");
                    }

                    if (!entityIndexById.TryGetValue(ov.EntityId, out int targetIndex))
                    {
                        throw new InvalidDataException($"Prefab '{layer.Name}' override references unknown entity '{ov.EntityId}'.");
                    }

                    if (ov.Removed)
                    {
                        removedIds ??= new HashSet<string>(StringComparer.Ordinal);
                        removedIds.Add(ov.EntityId);
                        continue;
                    }

                    ApplyOverride(entities[targetIndex], ov);
                }
            }

            if (removedIds is not null && removedIds.Count > 0)
            {
                // Cascade removal to any descendant whose Parent is removed.
                bool changed;
                do
                {
                    changed = false;
                    for (int i = 0; i < entities.Count; i++)
                    {
                        LevelEntityDesc candidate = entities[i];
                        if (!string.IsNullOrEmpty(candidate.Parent) &&
                            removedIds.Contains(candidate.Parent) &&
                            removedIds.Add(candidate.Id))
                        {
                            changed = true;
                        }
                    }
                }
                while (changed);

                for (int i = entities.Count - 1; i >= 0; i--)
                {
                    if (removedIds.Contains(entities[i].Id))
                    {
                        entities.RemoveAt(i);
                    }
                }

                entityIndexById.Clear();
                for (int i = 0; i < entities.Count; i++)
                {
                    entityIndexById[entities[i].Id] = i;
                }

                for (int i = connections.Count - 1; i >= 0; i--)
                {
                    if (removedIds.Contains(connections[i].From) || removedIds.Contains(connections[i].To))
                    {
                        connections.RemoveAt(i);
                    }
                }
            }

            if (layer.Connections is not null)
            {
                for (int i = 0; i < layer.Connections.Length; i++)
                {
                    LevelConnectionDesc conn = layer.Connections[i];
                    if (removedIds is not null && (removedIds.Contains(conn.From) || removedIds.Contains(conn.To)))
                    {
                        continue;
                    }

                    connections.Add(CloneConnection(conn));
                }
            }
        }

        PrefabDocument leaf = chain[0];
        return new LevelDocument
        {
            Version = 1,
            Name = leaf.Name,
            Entities = entities.ToArray(),
            Connections = connections.ToArray()
        };
    }

    /// <summary>
    /// Resolves and spawns a prefab with exclusive world access, including before the frame loop starts.
    /// Use <see cref="SpawnPrefabQueuedAsync"/> while simulation is running.
    /// </summary>
    /// <param name="world">The target <see cref="EntityWorld"/>.</param>
    /// <param name="uri">The prefab or prefab variant URI.</param>
    /// <param name="rootTransform">An optional root <see cref="Transform"/> composed onto all root entities of the spawned prefab.</param>
    /// <param name="idPrefix">An optional prefix prepended to all entity IDs, parent references, and connection endpoints so multiple instances coexist cleanly.</param>
    /// <param name="cancellationToken">A token to observe while awaiting I/O and feature application.</param>
    /// <returns>The spawned <see cref="LevelInstance"/> mapping prefixed entity IDs to live <see cref="EntityId"/> handles.</returns>
    public Task<LevelInstance> SpawnPrefabAsync(
        EntityWorld world,
        string uri,
        Transform? rootTransform = null,
        string? idPrefix = null,
        CancellationToken cancellationToken = default) =>
        SpawnCoreAsync(world, uri, rootTransform, idPrefix, false, cancellationToken);

    /// <summary>Prepares a prefab off the world and completes after the next world command boundary commits its spawn.</summary>
    /// <remarks>Requires an active command pump. Cancellation before commit leaves the world unchanged.</remarks>
    public Task<LevelInstance> SpawnPrefabQueuedAsync(
        EntityWorld world,
        string uri,
        Transform? rootTransform = null,
        string? idPrefix = null,
        CancellationToken cancellationToken = default) =>
        SpawnCoreAsync(world, uri, rootTransform, idPrefix, true, cancellationToken);

    private async Task<LevelInstance> SpawnCoreAsync(
        EntityWorld world, string uri, Transform? rootTransform, string? idPrefix, bool queued,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);

        LevelDocument document = await ResolveAsync(uri, cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrEmpty(idPrefix))
        {
            for (int i = 0; i < document.Entities.Length; i++)
            {
                LevelEntityDesc entity = document.Entities[i];
                entity.Id = string.Concat(idPrefix, entity.Id);
                if (!string.IsNullOrEmpty(entity.Parent))
                {
                    entity.Parent = string.Concat(idPrefix, entity.Parent);
                }
            }

            for (int i = 0; i < document.Connections.Length; i++)
            {
                LevelConnectionDesc conn = document.Connections[i];
                conn.From = string.Concat(idPrefix, conn.From);
                conn.To = string.Concat(idPrefix, conn.To);
            }
        }

        if (rootTransform.HasValue)
        {
            Transform root = rootTransform.Value;
            Quaternion rootRot = root.Rotation.LengthSquared() > 1e-12f
                ? Quaternion.Normalize(root.Rotation)
                : Quaternion.Identity;

            for (int i = 0; i < document.Entities.Length; i++)
            {
                LevelEntityDesc entity = document.Entities[i];
                if (!string.IsNullOrEmpty(entity.Parent))
                {
                    continue;
                }

                Transform local = entity.Transform is not null ? entity.Transform.ToTransform() : Transform.Identity;
                Vector3 composedPos = root.Position + Vector3.Transform(local.Position * root.Scale, rootRot);
                Quaternion composedRot = Quaternion.Normalize(rootRot * local.Rotation);
                Vector3 composedScale = root.Scale * local.Scale;

                entity.Transform = new LevelTransformDesc
                {
                    Position = composedPos,
                    Rotation = composedRot,
                    Scale = composedScale
                };
            }
        }

        LevelLoadPreparation preparation = await _levelLoader.PrepareDocumentAsync(document, cancellationToken).ConfigureAwait(false);
        return await (queued
            ? _levelLoader.CommitQueuedAsync(world, preparation, cancellationToken)
            : _levelLoader.CommitAsync(world, preparation, cancellationToken)).ConfigureAwait(false);
    }

    private static void ApplyOverride(LevelEntityDesc target, PrefabPropertyOverride ov)
    {
        if (ov.Transform is not null)
        {
            target.Transform = CloneTransform(ov.Transform);
        }

        if (ov.Model is not null)
        {
            target.Model = ov.Model;
        }

        if (ov.Components is not null)
        {
            if (target.Components is null || target.Components.Length == 0)
            {
                target.Components = CloneComponents(ov.Components);
            }
            else
            {
                var merged = new List<LevelComponentDesc>(target.Components.Length + ov.Components.Length);
                for (int i = 0; i < target.Components.Length; i++)
                {
                    merged.Add(CloneComponent(target.Components[i]));
                }

                for (int i = 0; i < ov.Components.Length; i++)
                {
                    LevelComponentDesc replacement = CloneComponent(ov.Components[i]);
                    int existingIdx = -1;
                    for (int j = 0; j < merged.Count; j++)
                    {
                        if (string.Equals(merged[j].Type, replacement.Type, StringComparison.OrdinalIgnoreCase))
                        {
                            existingIdx = j;
                            break;
                        }
                    }

                    if (existingIdx >= 0)
                    {
                        merged[existingIdx] = replacement;
                    }
                    else
                    {
                        merged.Add(replacement);
                    }
                }

                target.Components = merged.ToArray();
            }
        }
    }

    private static LevelEntityDesc CloneEntity(LevelEntityDesc src) => new()
    {
        Id = src.Id,
        Name = src.Name,
        Parent = src.Parent,
        Transform = src.Transform is not null ? CloneTransform(src.Transform) : null,
        Model = src.Model,
        Collider = src.Collider is not null ? CloneCollider(src.Collider) : null,
        Components = src.Components is not null ? CloneComponents(src.Components) : null,
        Transform2D = src.Transform2D is not null ? CloneTransform2D(src.Transform2D) : null,
        Collider2D = src.Collider2D is not null ? CloneCollider2D(src.Collider2D) : null
    };

    private static LevelTransformDesc CloneTransform(LevelTransformDesc src) => new()
    {
        Position = src.Position,
        Rotation = src.Rotation,
        Scale = src.Scale
    };

    private static LevelTransform2DDesc CloneTransform2D(LevelTransform2DDesc src) => new()
    {
        Position = src.Position,
        Rotation = src.Rotation,
        Scale = src.Scale,
        Depth = src.Depth
    };

    private static LevelColliderDesc CloneCollider(LevelColliderDesc src) => new()
    {
        Kind = src.Kind,
        Extents = src.Extents,
        Mesh = src.Mesh,
        Motion = src.Motion,
        Mass = src.Mass,
        Friction = src.Friction,
        Restitution = src.Restitution,
        Layer = src.Layer,
        Sensor = src.Sensor,
        UseCcd = src.UseCcd
    };

    private static LevelCollider2DDesc CloneCollider2D(LevelCollider2DDesc src) => new()
    {
        Kind = src.Kind,
        Extents = src.Extents,
        Motion = src.Motion,
        Density = src.Density,
        Friction = src.Friction,
        Restitution = src.Restitution,
        Layer = src.Layer,
        Sensor = src.Sensor,
        FixedRotation = src.FixedRotation,
        Bullet = src.Bullet,
        GravityScale = src.GravityScale
    };

    private static LevelComponentDesc[] CloneComponents(LevelComponentDesc[] src)
    {
        var copy = new LevelComponentDesc[src.Length];
        for (int i = 0; i < src.Length; i++)
        {
            copy[i] = CloneComponent(src[i]);
        }
        return copy;
    }

    private static LevelComponentDesc CloneComponent(LevelComponentDesc src) => new()
    {
        Type = src.Type,
        Payload = src.Payload.Length > 0 ? (byte[])src.Payload.Clone() : [],
        JsonPayload = src.JsonPayload
    };

    private static LevelConnectionDesc CloneConnection(LevelConnectionDesc src) => new()
    {
        From = src.From,
        Output = src.Output,
        To = src.To,
        Input = src.Input,
        Delay = src.Delay
    };
}
