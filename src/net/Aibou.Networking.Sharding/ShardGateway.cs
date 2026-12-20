namespace Aibou.Networking.Sharding;

/// <summary>
/// Soft-state client-facing gateway that terminates client connections, routes inputs to the player's authoritative primary shard, merges deduplicated views from primary and neighboring border shards with culling hysteresis, and supports seamless failover/resume on a backup gateway via <see cref="ShardDirectory"/>.
/// </summary>
public sealed class ShardGateway
{
    private readonly Dictionary<ShardId, ShardNode> _shards = [];
    private readonly Dictionary<ulong, ClientBinding> _clients = [];
    private ShardEntityState[] _shardScratch = [];
    private ShardId[] _neighborScratch = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="ShardGateway"/> class.
    /// </summary>
    /// <param name="gatewayId">Identifier of this gateway instance.</param>
    /// <param name="directory">Shared <see cref="ShardDirectory"/> used for authority lookup and soft-state session failover.</param>
    /// <param name="frameCountBeforeCulling">Number of view ticks an out-of-range entity remains visible before culling to eliminate border flicker (default 4).</param>
    public ShardGateway(string gatewayId, ShardDirectory directory, int frameCountBeforeCulling = 4)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gatewayId);
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentOutOfRangeException.ThrowIfNegative(frameCountBeforeCulling);

        GatewayId = gatewayId;
        Directory = directory;
        FrameCountBeforeCulling = frameCountBeforeCulling;
    }

    /// <summary>Gets the identifier of this gateway instance.</summary>
    public string GatewayId { get; }

    /// <summary>Gets the shared <see cref="ShardDirectory"/>.</summary>
    public ShardDirectory Directory { get; }

    /// <summary>Gets the culling hysteresis window in view ticks.</summary>
    public int FrameCountBeforeCulling { get; }

    /// <summary>Gets a value indicating whether this gateway is currently online.</summary>
    public bool IsOnline { get; private set; } = true;

    /// <summary>Gets the number of clients currently attached to this gateway.</summary>
    public int AttachedClientCount => _clients.Count;

    /// <summary>
    /// Registers a backend <see cref="ShardNode"/> reachable by this gateway.
    /// </summary>
    public void RegisterShard(ShardNode shard)
    {
        ArgumentNullException.ThrowIfNull(shard);
        _shards[shard.ShardId] = shard;
    }

    /// <summary>
    /// Connects a new client session, persisting soft-state metadata in <see cref="Directory"/> for failover.
    /// </summary>
    public bool ConnectClient(
        NetConnectionId clientConnection,
        ulong sessionToken,
        NetEntityId playerEntityId,
        float viewRadius)
    {
        if (!IsOnline || !clientConnection.IsValid || sessionToken == 0UL || !playerEntityId.IsValid)
        {
            return false;
        }

        if (!Directory.TryGetLease(playerEntityId, out ShardEntityLease lease))
        {
            return false;
        }

        var session = new ShardClientSession(sessionToken, playerEntityId, lease.OwnerShard, viewRadius);
        Directory.RegisterSession(session);
        _clients[sessionToken] = new ClientBinding(clientConnection, session);
        return true;
    }

    /// <summary>
    /// Resumes an existing client session on this (backup) gateway using <paramref name="sessionToken"/> and <see cref="Directory"/> after a primary gateway crash.
    /// </summary>
    public bool ResumeClient(NetConnectionId newClientConnection, ulong sessionToken, out ShardClientSession resumedSession)
    {
        if (!IsOnline || !newClientConnection.IsValid || !Directory.TryGetSession(sessionToken, out ShardClientSession stored))
        {
            resumedSession = default;
            return false;
        }

        ShardId currentPrimary = stored.PrimaryShard;
        if (Directory.TryGetLease(stored.PlayerEntityId, out ShardEntityLease lease))
        {
            currentPrimary = lease.OwnerShard;
        }

        resumedSession = stored with { PrimaryShard = currentPrimary };
        Directory.RegisterSession(resumedSession);
        _clients[sessionToken] = new ClientBinding(newClientConnection, resumedSession);
        return true;
    }

    /// <summary>
    /// Simulates a sudden crash of this gateway by dropping all local in-memory client bindings while leaving authoritative shards and <see cref="Directory"/> intact.
    /// </summary>
    public void SimulateCrash()
    {
        IsOnline = false;
        _clients.Clear();
    }

    /// <summary>
    /// Routes a client movement input to the player's current authoritative primary shard (automatically tracking shard handoffs via <see cref="Directory"/>).
    /// </summary>
    public bool RouteClientMoveInput(
        ulong sessionToken,
        float targetX,
        float targetY,
        float targetZ,
        NetTick tick)
    {
        if (!IsOnline || !_clients.TryGetValue(sessionToken, out ClientBinding? binding))
        {
            return false;
        }

        if (!Directory.TryGetLease(binding.Session.PlayerEntityId, out ShardEntityLease lease) ||
            !_shards.TryGetValue(lease.OwnerShard, out ShardNode? primaryShard))
        {
            return false;
        }

        if (lease.OwnerShard != binding.Session.PrimaryShard)
        {
            binding.Session = binding.Session with { PrimaryShard = lease.OwnerShard };
            Directory.UpdateSessionPrimaryShard(sessionToken, lease.OwnerShard);
        }

        return primaryShard.MoveEntity(binding.Session.PlayerEntityId, targetX, targetY, targetZ, tick);
    }

    /// <summary>
    /// Builds a deduplicated, hysteresis-stabilized merged view of entities visible to <paramref name="sessionToken"/> across its primary shard and neighboring border shards.
    /// </summary>
    /// <exception cref="ArgumentException">The results span cannot hold the full view. Culling grace is not advanced.</exception>
    public int BuildMergedView(ulong sessionToken, Span<ShardEntityState> results)
    {
        if (!IsOnline || !_clients.TryGetValue(sessionToken, out ClientBinding? binding))
        {
            return 0;
        }

        NetEntityId playerId = binding.Session.PlayerEntityId;
        if (!Directory.TryGetLease(playerId, out ShardEntityLease playerLease) ||
            !_shards.TryGetValue(playerLease.OwnerShard, out ShardNode? primaryShard))
        {
            return 0;
        }

        if (playerLease.OwnerShard != binding.Session.PrimaryShard)
        {
            binding.Session = binding.Session with { PrimaryShard = playerLease.OwnerShard };
            Directory.UpdateSessionPrimaryShard(sessionToken, playerLease.OwnerShard);
        }

        if (!primaryShard.TryGetEntityState(playerId, out ShardEntityState playerState))
        {
            return 0;
        }

        float viewX = playerState.X;
        float viewZ = playerState.Z;
        float radiusSq = binding.Session.ViewRadius * binding.Session.ViewRadius;

        binding.MergedScratch.Clear();
        CollectFromShard(primaryShard, viewX, viewZ, radiusSq, binding.MergedScratch);

        int neighborCount = Directory.FindBorderNeighborShards(viewX, viewZ, primaryShard.ShardId, ref _neighborScratch);
        for (int i = 0; i < neighborCount; i++)
        {
            if (_shards.TryGetValue(_neighborScratch[i], out ShardNode? neighbor))
            {
                CollectFromShard(neighbor, viewX, viewZ, radiusSq, binding.MergedScratch);
            }
        }

        // Update hysteresis state: entities inside range reset grace counter; recently visible entities persist for FrameCountBeforeCulling ticks.
        binding.GraceScratch.Clear();
        foreach (KeyValuePair<NetEntityId, VisibleEntry> kvp in binding.Visible)
        {
            if (!binding.MergedScratch.ContainsKey(kvp.Key))
            {
                if (kvp.Value.RemainingGrace > 0)
                {
                    binding.GraceScratch.Add((kvp.Key, new VisibleEntry(kvp.Value.State, kvp.Value.RemainingGrace - 1)));
                }
            }
        }

        int required = binding.MergedScratch.Count + binding.GraceScratch.Count;
        if (results.Length < required)
        {
            throw new ArgumentException($"The merged view requires {required} states.", nameof(results));
        }

        binding.Visible.Clear();
        foreach (KeyValuePair<NetEntityId, ShardEntityState> kvp in binding.MergedScratch)
        {
            binding.Visible[kvp.Key] = new VisibleEntry(kvp.Value, FrameCountBeforeCulling);
        }

        for (int i = 0; i < binding.GraceScratch.Count; i++)
        {
            (NetEntityId id, VisibleEntry entry) = binding.GraceScratch[i];
            binding.Visible[id] = entry;
        }

        int count = 0;
        foreach (VisibleEntry entry in binding.Visible.Values)
        {
            results[count++] = entry.State;
        }

        return count;
    }

    private void CollectFromShard(
        ShardNode shard,
        float viewX,
        float viewZ,
        float radiusSq,
        Dictionary<NetEntityId, ShardEntityState> merged)
    {
        if (_shardScratch.Length < shard.TrackedStateCount)
        {
            _shardScratch = new ShardEntityState[System.Math.Max(shard.TrackedStateCount, _shardScratch.Length * 2)];
        }
        int tracked = shard.CopyTrackedStates(_shardScratch);
        for (int i = 0; i < tracked; i++)
        {
            ShardEntityState state = _shardScratch[i];
            float dx = state.X - viewX;
            float dz = state.Z - viewZ;
            if ((dx * dx) + (dz * dz) > radiusSq)
            {
                continue;
            }

            bool isAuthFromThisShard = shard.IsEffectiveAuthority(state.NetId);
            if (!merged.TryGetValue(state.NetId, out ShardEntityState existing))
            {
                merged[state.NetId] = state;
            }
            else if (isAuthFromThisShard || state.Epoch > existing.Epoch || (state.Epoch == existing.Epoch && state.Sequence > existing.Sequence))
            {
                merged[state.NetId] = state;
            }
        }
    }

    private readonly record struct VisibleEntry(ShardEntityState State, int RemainingGrace);

    private sealed class ClientBinding(NetConnectionId connectionId, ShardClientSession session)
    {
        public NetConnectionId ConnectionId { get; } = connectionId;
        public ShardClientSession Session = session;
        public readonly Dictionary<NetEntityId, VisibleEntry> Visible = [];
        public readonly Dictionary<NetEntityId, ShardEntityState> MergedScratch = [];
        public readonly List<(NetEntityId Id, VisibleEntry Entry)> GraceScratch = [];
    }
}
