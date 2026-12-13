using Aibou.Networking;

namespace Aibou.World.Networking;

/// <summary>
/// Maintains an AOT-safe, reflection-free registry of replicated component serializers and computes a deterministic <see cref="ProtocolHash"/> verified on every packet header.
/// </summary>
public sealed class NetComponentRegistry
{
    /// <summary>
    /// The maximum number of distinct replicated component types supported per registry.
    /// </summary>
    public const int MaxComponentTypes = 32;

    private readonly List<INetComponentStore> _stores = [];
    private uint _protocolHash = 2166136261u;

    /// <summary>
    /// Gets the number of registered replicated component types.
    /// </summary>
    public int Count => _stores.Count;

    /// <summary>
    /// Gets the deterministic 32-bit FNV-1a protocol hash computed from the registered component type names and field counts.
    /// </summary>
    public uint ProtocolHash => _protocolHash;

    /// <summary>
    /// Registers an <see cref="INetComponentSerializer{T}"/> and updates <see cref="ProtocolHash"/>.
    /// </summary>
    /// <typeparam name="T">The unmanaged ECS component type to replicate.</typeparam>
    /// <param name="serializer">The serializer implementation for <typeparamref name="T"/>.</param>
    /// <returns>The assigned zero-based component type index.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="serializer"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The registry has reached <see cref="MaxComponentTypes"/> or <see cref="INetComponentSerializer{T}.FieldCount"/> is invalid.</exception>
    public int Register<T>(INetComponentSerializer<T> serializer) where T : unmanaged
    {
        ArgumentNullException.ThrowIfNull(serializer);

        if (_stores.Count >= MaxComponentTypes)
        {
            throw new InvalidOperationException($"Cannot register more than {MaxComponentTypes} replicated component types.");
        }

        if (serializer.FieldCount is < 1 or > 64)
        {
            throw new InvalidOperationException("Serializer FieldCount must be between 1 and 64 inclusive.");
        }

        if (string.IsNullOrWhiteSpace(serializer.TypeName))
        {
            throw new InvalidOperationException("Serializer TypeName must be non-empty.");
        }

        int index = _stores.Count;
        _stores.Add(new NetComponentStore<T>(index, serializer));
        MixProtocolHash(serializer.TypeName, serializer.FieldCount);
        return index;
    }

    /// <summary>
    /// Creates a new <see cref="NetComponentRegistry"/> with the built-in <see cref="NetTransform3D"/> component pre-registered.
    /// </summary>
    /// <param name="transformSerializer">Optional custom <see cref="NetTransform3DSerializer"/> configuration.</param>
    /// <returns>A configured <see cref="NetComponentRegistry"/> instance.</returns>
    public static NetComponentRegistry CreateDefault(NetTransform3DSerializer? transformSerializer = null)
    {
        var registry = new NetComponentRegistry();
        registry.Register(transformSerializer ?? new NetTransform3DSerializer());
        return registry;
    }

    internal INetComponentStore[] CreateRuntimeStores(
        int maxNetEntities,
        int maxConnections,
        int sentSnapshotRingCapacity,
        int baselineRingDepth = 4,
        int maxInScopePerConnection = 1024)
    {
        var runtime = new INetComponentStore[_stores.Count];
        for (int i = 0; i < _stores.Count; i++)
        {
            runtime[i] = _stores[i].CreateRuntimeInstance(
                maxNetEntities,
                maxConnections,
                sentSnapshotRingCapacity,
                baselineRingDepth,
                maxInScopePerConnection);
        }

        return runtime;
    }

    private void MixProtocolHash(string typeName, int fieldCount)
    {
        uint hash = _protocolHash;
        for (int i = 0; i < typeName.Length; i++)
        {
            hash ^= (byte)(typeName[i] & 0xFF);
            hash = unchecked(hash * 16777619u);
            hash ^= (byte)(typeName[i] >> 8);
            hash = unchecked(hash * 16777619u);
        }

        hash ^= (uint)fieldCount;
        hash = unchecked(hash * 16777619u);
        _protocolHash = hash == 0 ? 1u : hash;
    }
}
