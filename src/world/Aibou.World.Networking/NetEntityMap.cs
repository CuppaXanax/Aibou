using System.Runtime.CompilerServices;
using Aibou.Networking;
using Aibou.World;

namespace Aibou.World.Networking;

/// <summary>
/// Provides an O(1), allocation-free bidirectional mapping between server-allocated <see cref="NetEntityId"/> values and host-local <see cref="EntityId"/> values using flat arrays.
/// </summary>
public sealed class NetEntityMap
{
    private readonly EntityId[] _byNetIndex;
    private readonly NetEntityId[] _byNetStoredId;
    private readonly NetEntityId[] _byEntitySlot;
    private readonly EntityId[] _byEntityStoredId;

    /// <summary>
    /// Initializes a new instance of the <see cref="NetEntityMap"/> class.
    /// </summary>
    /// <param name="maxNetEntities">The maximum number of network entity slots supported.</param>
    /// <param name="maxLocalEntities">The maximum number of host-local entity slots supported.</param>
    /// <exception cref="ArgumentOutOfRangeException">Either capacity is less than or equal to zero.</exception>
    public NetEntityMap(int maxNetEntities = 16384, int maxLocalEntities = 131072)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxNetEntities);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLocalEntities);

        _byNetIndex = new EntityId[maxNetEntities];
        _byNetStoredId = new NetEntityId[maxNetEntities];
        _byEntitySlot = new NetEntityId[maxLocalEntities];
        _byEntityStoredId = new EntityId[maxLocalEntities];
    }

    /// <summary>
    /// Gets the maximum number of network entity slots supported by this map.
    /// </summary>
    public int MaxNetEntities => _byNetIndex.Length;

    /// <summary>
    /// Gets the maximum number of host-local entity slots supported by this map.
    /// </summary>
    public int MaxLocalEntities => _byEntitySlot.Length;

    /// <summary>
    /// Gets the number of active bindings currently stored in this map.
    /// </summary>
    public int Count { get; private set; }

    /// <summary>
    /// Binds <paramref name="netId"/> to <paramref name="entityId"/> in both directions.
    /// </summary>
    /// <param name="netId">The valid network entity identifier.</param>
    /// <param name="entityId">The valid host-local entity identifier.</param>
    /// <returns><see langword="true"/> if the binding succeeded; otherwise, <see langword="false"/> if either identifier is invalid or out of range.</returns>
    public bool TryBind(NetEntityId netId, EntityId entityId) =>
        TryBind(netId, entityId, out _, out _);

    internal bool TryBind(
        NetEntityId netId,
        EntityId entityId,
        out EntityId evictedByNetSlot,
        out EntityId evictedByEntitySlot)
    {
        evictedByNetSlot = EntityId.Invalid;
        evictedByEntitySlot = EntityId.Invalid;

        if (!netId.IsValid || !entityId.IsValid)
        {
            return false;
        }

        int netIndex = netId.Index;
        int entitySlot = entityId.SlotIndex;
        if ((uint)netIndex >= (uint)_byNetIndex.Length || (uint)entitySlot >= (uint)_byEntitySlot.Length)
        {
            return false;
        }

        // Remove any stale binding occupying either slot first, reporting evicted local entities so callers can despawn ghosts (B3).
        if (_byNetStoredId[netIndex].IsValid)
        {
            evictedByNetSlot = _byNetIndex[netIndex];
            Unbind(_byNetStoredId[netIndex]);
        }

        if (_byEntityStoredId[entitySlot].IsValid)
        {
            evictedByEntitySlot = _byEntityStoredId[entitySlot];
            UnbindByEntity(_byEntityStoredId[entitySlot]);
        }

        _byNetIndex[netIndex] = entityId;
        _byNetStoredId[netIndex] = netId;
        _byEntitySlot[entitySlot] = netId;
        _byEntityStoredId[entitySlot] = entityId;
        Count++;
        return true;
    }

    internal bool TryGetNetIdByEntitySlot(int entitySlot, out NetEntityId netId, out EntityId storedEntity)
    {
        if ((uint)entitySlot < (uint)_byEntitySlot.Length && _byEntityStoredId[entitySlot].IsValid)
        {
            netId = _byEntitySlot[entitySlot];
            storedEntity = _byEntityStoredId[entitySlot];
            return true;
        }

        netId = NetEntityId.Invalid;
        storedEntity = EntityId.Invalid;
        return false;
    }

    /// <summary>
    /// Removes the binding for <paramref name="netId"/> if present.
    /// </summary>
    /// <param name="netId">The network entity identifier to unbind.</param>
    /// <returns><see langword="true"/> if a matching binding was removed; otherwise, <see langword="false"/>.</returns>
    public bool Unbind(NetEntityId netId)
    {
        if (!netId.IsValid)
        {
            return false;
        }

        int netIndex = netId.Index;
        if ((uint)netIndex >= (uint)_byNetIndex.Length || _byNetStoredId[netIndex] != netId)
        {
            return false;
        }

        EntityId entityId = _byNetIndex[netIndex];
        _byNetIndex[netIndex] = EntityId.Invalid;
        _byNetStoredId[netIndex] = NetEntityId.Invalid;

        int entitySlot = entityId.SlotIndex;
        if ((uint)entitySlot < (uint)_byEntitySlot.Length && _byEntityStoredId[entitySlot] == entityId)
        {
            _byEntitySlot[entitySlot] = NetEntityId.Invalid;
            _byEntityStoredId[entitySlot] = EntityId.Invalid;
        }

        Count--;
        return true;
    }

    /// <summary>
    /// Removes the binding for <paramref name="entityId"/> if present.
    /// </summary>
    /// <param name="entityId">The host-local entity identifier to unbind.</param>
    /// <returns><see langword="true"/> if a matching binding was removed; otherwise, <see langword="false"/>.</returns>
    public bool UnbindByEntity(EntityId entityId)
    {
        if (!entityId.IsValid)
        {
            return false;
        }

        int entitySlot = entityId.SlotIndex;
        if ((uint)entitySlot >= (uint)_byEntitySlot.Length || _byEntityStoredId[entitySlot] != entityId)
        {
            return false;
        }

        NetEntityId netId = _byEntitySlot[entitySlot];
        return Unbind(netId);
    }

    /// <summary>
    /// Attempts to resolve <paramref name="netId"/> to its host-local <see cref="EntityId"/> in O(1) time.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetEntity(NetEntityId netId, out EntityId entityId)
    {
        int netIndex = netId.Index;
        if (netId.IsValid && (uint)netIndex < (uint)_byNetIndex.Length && _byNetStoredId[netIndex] == netId)
        {
            entityId = _byNetIndex[netIndex];
            return true;
        }

        entityId = EntityId.Invalid;
        return false;
    }

    /// <summary>
    /// Attempts to resolve <paramref name="entityId"/> to its <see cref="NetEntityId"/> in O(1) time.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetNetId(EntityId entityId, out NetEntityId netId)
    {
        int entitySlot = entityId.SlotIndex;
        if (entityId.IsValid && (uint)entitySlot < (uint)_byEntitySlot.Length && _byEntityStoredId[entitySlot] == entityId)
        {
            netId = _byEntitySlot[entitySlot];
            return true;
        }

        netId = NetEntityId.Invalid;
        return false;
    }

    /// <summary>
    /// Clears all active bindings in the map.
    /// </summary>
    public void Clear()
    {
        Array.Clear(_byNetIndex, 0, _byNetIndex.Length);
        Array.Clear(_byNetStoredId, 0, _byNetStoredId.Length);
        Array.Clear(_byEntitySlot, 0, _byEntitySlot.Length);
        Array.Clear(_byEntityStoredId, 0, _byEntityStoredId.Length);
        Count = 0;
    }
}
