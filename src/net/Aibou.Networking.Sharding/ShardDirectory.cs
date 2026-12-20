using System.Collections.Concurrent;

namespace Aibou.Networking.Sharding;

/// <summary>
/// Thread-safe monotonic-epoch shard directory mapping <see cref="NetEntityId"/> to <see cref="ShardEntityLease"/>, spatial <see cref="ShardBounds"/>, and soft-state <see cref="ShardClientSession"/> records.
/// </summary>
public sealed class ShardDirectory
{
    private readonly Lock _gate = new();
    private readonly Dictionary<NetEntityId, ShardEntityLease> _leases = [];
    private readonly List<ShardBounds> _bounds = [];
    private readonly ConcurrentDictionary<ulong, ShardClientSession> _sessions = new();

    /// <summary>Gets the number of entities currently registered in the directory.</summary>
    public int EntityCount
    {
        get
        {
            lock (_gate)
            {
                return _leases.Count;
            }
        }
    }

    /// <summary>Gets the number of active client sessions stored in the directory.</summary>
    public int SessionCount => _sessions.Count;

    /// <summary>
    /// Registers or replaces the spatial partition bounds for a shard.
    /// </summary>
    public void RegisterShardBounds(ShardBounds bounds)
    {
        lock (_gate)
        {
            for (int i = 0; i < _bounds.Count; i++)
            {
                if (_bounds[i].ShardId == bounds.ShardId)
                {
                    _bounds[i] = bounds;
                    return;
                }
            }

            _bounds.Add(bounds);
        }
    }

    /// <summary>
    /// Finds the primary shard whose partition contains (<paramref name="x"/>, <paramref name="z"/>).
    /// </summary>
    public bool TryFindPrimaryShard(float x, float z, out ShardId shardId)
    {
        lock (_gate)
        {
            for (int i = 0; i < _bounds.Count; i++)
            {
                if (_bounds[i].Contains(x, z))
                {
                    shardId = _bounds[i].ShardId;
                    return true;
                }
            }
        }

        shardId = ShardId.Invalid;
        return false;
    }

    /// <summary>
    /// Finds all neighboring shards (excluding <paramref name="primaryShard"/>) whose extended border band covers (<paramref name="x"/>, <paramref name="z"/>).
    /// </summary>
    /// <exception cref="ArgumentException">The results span cannot hold all matching neighbors.</exception>
    public int FindBorderNeighborShards(float x, float z, ShardId primaryShard, Span<ShardId> results)
    {
        lock (_gate)
        {
            return CollectBorderNeighbors(x, z, primaryShard, results);
        }
    }

    internal int FindBorderNeighborShards(float x, float z, ShardId primaryShard, ref ShardId[] scratch)
    {
        lock (_gate)
        {
            // Size and enumerate under one lock so registration cannot invalidate the upper bound.
            if (scratch.Length < _bounds.Count)
            {
                scratch = new ShardId[_bounds.Count];
            }
            return CollectBorderNeighbors(x, z, primaryShard, scratch);
        }
    }

    private int CollectBorderNeighbors(float x, float z, ShardId primaryShard, Span<ShardId> results)
    {
        int count = 0;
        foreach (ShardBounds b in _bounds)
        {
            if (b.ShardId != primaryShard && b.IntersectsExtended(x, z))
            {
                if (count == results.Length)
                {
                    throw new ArgumentException("Insufficient space for all border neighbors.", nameof(results));
                }
                results[count++] = b.ShardId;
            }
        }

        return count;
    }

    /// <summary>
    /// Registers a new entity on <paramref name="initialShard"/> with monotonic epoch 1.
    /// </summary>
    public ShardEntityLease RegisterEntity(NetEntityId netId, ShardId initialShard)
    {
        if (!netId.IsValid)
        {
            throw new ArgumentException("NetEntityId must be valid.", nameof(netId));
        }

        if (!initialShard.IsValid)
        {
            throw new ArgumentException("ShardId must be valid.", nameof(initialShard));
        }

        lock (_gate)
        {
            if (_leases.ContainsKey(netId))
            {
                throw new InvalidOperationException($"Entity {netId} is already registered in ShardDirectory.");
            }

            var lease = new ShardEntityLease(initialShard, 1u);
            _leases[netId] = lease;
            return lease;
        }
    }

    /// <summary>
    /// Unregisters an entity from the directory.
    /// </summary>
    public bool UnregisterEntity(NetEntityId netId)
    {
        lock (_gate)
        {
            return _leases.Remove(netId);
        }
    }

    /// <summary>
    /// Looks up the current monotonic-epoch authority lease for <paramref name="netId"/>.
    /// </summary>
    public bool TryGetLease(NetEntityId netId, out ShardEntityLease lease)
    {
        lock (_gate)
        {
            return _leases.TryGetValue(netId, out lease);
        }
    }

    /// <summary>
    /// Atomically fences and commits an authority transfer from <paramref name="expectedSource"/> to <paramref name="targetShard"/> at <paramref name="targetEpoch"/>.
    /// Succeeds only if the current lease is (<paramref name="expectedSource"/>, <paramref name="targetEpoch"/> - 1).
    /// Also returns <see langword="true"/> idempotently if the lease is already (<paramref name="targetShard"/>, <paramref name="targetEpoch"/>).
    /// </summary>
    public bool TryCommitTransfer(
        NetEntityId netId,
        ShardId expectedSource,
        ShardId targetShard,
        uint targetEpoch,
        out ShardEntityLease currentLease)
    {
        if (!netId.IsValid || !expectedSource.IsValid || !targetShard.IsValid || targetEpoch <= 1u)
        {
            currentLease = default;
            return false;
        }

        lock (_gate)
        {
            if (!_leases.TryGetValue(netId, out ShardEntityLease existing))
            {
                currentLease = default;
                return false;
            }

            if (existing.OwnerShard == targetShard && existing.Epoch == targetEpoch)
            {
                currentLease = existing;
                return true;
            }

            if (existing.OwnerShard == expectedSource && existing.Epoch == targetEpoch - 1u)
            {
                var updated = new ShardEntityLease(targetShard, targetEpoch);
                _leases[netId] = updated;
                currentLease = updated;
                return true;
            }

            currentLease = existing;
            return false;
        }
    }

    /// <summary>
    /// Atomically aborts a timed-out transfer by advancing the epoch to <paramref name="abortedEpoch"/> while retaining <paramref name="expectedSource"/> as owner, fencing any late <c>Prepare</c> message for <paramref name="abortedEpoch"/>.
    /// </summary>
    public bool TryAbortTransfer(
        NetEntityId netId,
        ShardId expectedSource,
        uint abortedEpoch,
        out ShardEntityLease currentLease)
    {
        if (!netId.IsValid || !expectedSource.IsValid || abortedEpoch <= 1u)
        {
            currentLease = default;
            return false;
        }

        lock (_gate)
        {
            if (!_leases.TryGetValue(netId, out ShardEntityLease existing))
            {
                currentLease = default;
                return false;
            }

            if (existing.OwnerShard == expectedSource && existing.Epoch == abortedEpoch - 1u)
            {
                var fenced = new ShardEntityLease(expectedSource, abortedEpoch);
                _leases[netId] = fenced;
                currentLease = fenced;
                return true;
            }

            currentLease = existing;
            return false;
        }
    }

    /// <summary>
    /// Stores or updates a soft-state client session record for gateway failover.
    /// </summary>
    public void RegisterSession(ShardClientSession session)
    {
        _sessions[session.SessionToken] = session;
    }

    /// <summary>
    /// Updates the primary shard recorded for an active client session.
    /// </summary>
    public bool UpdateSessionPrimaryShard(ulong sessionToken, ShardId newPrimaryShard)
    {
        if (!newPrimaryShard.IsValid || !_sessions.TryGetValue(sessionToken, out ShardClientSession existing))
        {
            return false;
        }

        _sessions[sessionToken] = existing with { PrimaryShard = newPrimaryShard };
        return true;
    }

    /// <summary>
    /// Looks up a soft-state client session by token.
    /// </summary>
    public bool TryGetSession(ulong sessionToken, out ShardClientSession session) =>
        _sessions.TryGetValue(sessionToken, out session);

    /// <summary>
    /// Removes a client session from the directory.
    /// </summary>
    public bool RemoveSession(ulong sessionToken) =>
        _sessions.TryRemove(sessionToken, out _);
}
