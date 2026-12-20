namespace Aibou.Networking.Sharding;

/// <summary>
/// Authoritative MMO shard server node supporting S2S border-band proxy replication and 3-phase monotonic-epoch fenced authority handoffs (<c>Prepare</c> -&gt; <c>Accept</c> -&gt; <c>Commit</c>) with timeout abort so every entity has strictly one authority even under packet loss.
/// </summary>
public sealed class ShardNode
{
    private readonly Dictionary<NetEntityId, EntityRecord> _entities = [];
    private readonly Dictionary<ShardId, PeerLink> _peers = [];
    private readonly List<NetEntityId> _iterationScratch = [];
    private readonly byte[] _wireScratch = new byte[ShardAuthorityTransfer.MaxWireBytes];
    private ShardId[] _neighborScratch = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="ShardNode"/> class.
    /// </summary>
    /// <param name="bounds">The 2D XZ spatial partition and border band owned by this shard.</param>
    /// <param name="directory">The shared monotonic-epoch <see cref="ShardDirectory"/>.</param>
    /// <param name="transferTimeoutTicks">Number of ticks to wait for <c>Accept</c> before fencing and aborting a handoff back to this shard.</param>
    public ShardNode(ShardBounds bounds, ShardDirectory directory, int transferTimeoutTicks = 12)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(transferTimeoutTicks);

        Bounds = bounds;
        Directory = directory;
        TransferTimeoutTicks = transferTimeoutTicks;
        directory.RegisterShardBounds(bounds);
    }

    /// <summary>Gets the identifier of this shard.</summary>
    public ShardId ShardId => Bounds.ShardId;

    /// <summary>Gets the spatial partition and border band owned by this shard.</summary>
    public ShardBounds Bounds { get; }

    /// <summary>Gets the shared <see cref="ShardDirectory"/> used for monotonic-epoch fencing.</summary>
    public ShardDirectory Directory { get; }

    /// <summary>Gets the handoff timeout in ticks before aborting back to the source shard.</summary>
    public int TransferTimeoutTicks { get; }

    /// <summary>Gets the total number of completed outgoing authority handoffs from this shard.</summary>
    public long TransfersCommittedOut { get; private set; }

    /// <summary>Gets the total number of completed incoming authority handoffs accepted by this shard.</summary>
    public long TransfersAcceptedIn { get; private set; }

    /// <summary>Gets the total number of outgoing handoffs aborted back to this shard after timeout.</summary>
    public long TransfersAborted { get; private set; }

    /// <summary>
    /// Registers a server-to-server <see cref="INetTransport"/> link to a peer shard.
    /// </summary>
    public void AddPeerLink(ShardId peerShard, INetTransport transport, NetConnectionId peerConnectionId)
    {
        ArgumentNullException.ThrowIfNull(transport);
        if (!peerShard.IsValid || peerShard == ShardId)
        {
            throw new ArgumentException("Peer shard must be valid and distinct from this shard.", nameof(peerShard));
        }

        _peers[peerShard] = new PeerLink(transport, peerConnectionId);
    }

    /// <summary>
    /// Spawns a new authoritative entity on this shard and registers its initial epoch lease in <see cref="Directory"/>.
    /// </summary>
    public ShardEntityState SpawnAuthoritativeEntity(NetEntityId netId, float x, float y, float z)
    {
        ShardEntityLease lease = Directory.RegisterEntity(netId, ShardId);
        var rec = new EntityRecord
        {
            NetId = netId,
            Role = ShardEntityRole.Authoritative,
            AuthoritativeShard = ShardId,
            Epoch = lease.Epoch,
            X = x,
            Y = y,
            Z = z,
            Sequence = 1u,
        };

        _entities[netId] = rec;
        return ToState(rec);
    }

    /// <summary>
    /// Returns <see langword="true"/> if and only if this shard is currently the sole effective authority for <paramref name="netId"/> according to both local role and the monotonic-epoch <see cref="Directory"/> fence.
    /// </summary>
    public bool IsEffectiveAuthority(NetEntityId netId)
    {
        if (!_entities.TryGetValue(netId, out EntityRecord? rec))
        {
            return false;
        }

        if (rec.Role is not (ShardEntityRole.Authoritative or ShardEntityRole.TransferringOut))
        {
            return false;
        }

        return Directory.TryGetLease(netId, out ShardEntityLease lease) &&
               lease.OwnerShard == ShardId &&
               lease.Epoch == rec.Epoch;
    }

    /// <summary>
    /// Gets the local role of <paramref name="netId"/> on this shard.
    /// </summary>
    public ShardEntityRole GetEntityRole(NetEntityId netId) =>
        _entities.TryGetValue(netId, out EntityRecord? rec) ? rec.Role : ShardEntityRole.None;

    /// <summary>
    /// Attempts to read the current state snapshot of <paramref name="netId"/> tracked on this shard (authoritative or border proxy).
    /// </summary>
    public bool TryGetEntityState(NetEntityId netId, out ShardEntityState state)
    {
        if (_entities.TryGetValue(netId, out EntityRecord? rec))
        {
            state = ToState(rec);
            return true;
        }

        state = default;
        return false;
    }

    /// <summary>Gets the number of states required by <see cref="CopyTrackedStates"/>.</summary>
    public int TrackedStateCount => _entities.Count;

    /// <summary>
    /// Copies all tracked entity states (authoritative and border proxies) on this shard into <paramref name="destination"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The destination is shorter than <see cref="TrackedStateCount"/>.</exception>
    public int CopyTrackedStates(Span<ShardEntityState> destination)
    {
        if (destination.Length < TrackedStateCount)
        {
            throw new ArgumentException("Insufficient space for all tracked states.", nameof(destination));
        }

        int count = 0;
        foreach (EntityRecord rec in _entities.Values)
        {
            destination[count++] = ToState(rec);
        }

        return count;
    }

    /// <summary>
    /// Moves an authoritative entity to (<paramref name="x"/>, <paramref name="y"/>, <paramref name="z"/>). If the new coordinates lie in another shard's partition, initiates a 3-phase fenced authority handoff.
    /// </summary>
    public bool MoveEntity(
        NetEntityId netId,
        float x,
        float y,
        float z,
        NetTick tick,
        float vx = 0f,
        float vy = 0f,
        float vz = 0f)
    {
        if (!_entities.TryGetValue(netId, out EntityRecord? rec) || rec.Role != ShardEntityRole.Authoritative)
        {
            return false;
        }

        if (!Directory.TryGetLease(netId, out ShardEntityLease lease) ||
            lease.OwnerShard != ShardId ||
            lease.Epoch != rec.Epoch)
        {
            return false;
        }

        rec.X = x;
        rec.Y = y;
        rec.Z = z;
        rec.Vx = vx;
        rec.Vy = vy;
        rec.Vz = vz;
        rec.Sequence++;

        if (!Bounds.Contains(x, z) &&
            Directory.TryFindPrimaryShard(x, z, out ShardId targetShard) &&
            targetShard != ShardId &&
            _peers.ContainsKey(targetShard))
        {
            rec.Role = ShardEntityRole.TransferringOut;
            rec.PendingTargetShard = targetShard;
            rec.PendingTargetEpoch = rec.Epoch + 1u;
            rec.TransferStartedTick = tick.Value;
            rec.LastTransferSendTick = tick.Value;
            SendTransferMessage(
                targetShard,
                new ShardAuthorityTransfer(
                    ShardTransferMessageKind.Prepare,
                    netId,
                    ShardId,
                    targetShard,
                    rec.PendingTargetEpoch,
                    tick.Value,
                    rec.X,
                    rec.Y,
                    rec.Z,
                    rec.Vx,
                    rec.Vy,
                    rec.Vz,
                    rec.Sequence));
        }

        return true;
    }

    /// <summary>
    /// Advances this shard by one fixed tick: processes incoming S2S messages, retries or aborts timed-out handoffs, and replicates border-band proxies to neighboring shards.
    /// </summary>
    public void StepTick(NetTick tick)
    {
        ProcessIncomingPeerMessages(tick);

        _iterationScratch.Clear();
        foreach (NetEntityId id in _entities.Keys)
        {
            _iterationScratch.Add(id);
        }

        for (int i = 0; i < _iterationScratch.Count; i++)
        {
            NetEntityId netId = _iterationScratch[i];
            if (!_entities.TryGetValue(netId, out EntityRecord? rec))
            {
                continue;
            }

            if (rec.Role == ShardEntityRole.TransferringOut)
            {
                StepOutgoingTransfer(rec, tick);
            }
            else if (rec.Role == ShardEntityRole.Authoritative)
            {
                if (Directory.TryGetLease(netId, out ShardEntityLease lease) &&
                    (lease.OwnerShard != ShardId || lease.Epoch > rec.Epoch))
                {
                    rec.Role = ShardEntityRole.BorderProxy;
                    rec.AuthoritativeShard = lease.OwnerShard;
                    rec.Epoch = lease.Epoch;
                    continue;
                }

                // If an entity sits outside our bounds (for example after an aborted transfer), re-initiate handoff.
                if (!Bounds.Contains(rec.X, rec.Z) &&
                    Directory.TryFindPrimaryShard(rec.X, rec.Z, out ShardId targetShard) &&
                    targetShard != ShardId &&
                    _peers.ContainsKey(targetShard))
                {
                    rec.Role = ShardEntityRole.TransferringOut;
                    rec.PendingTargetShard = targetShard;
                    rec.PendingTargetEpoch = rec.Epoch + 1u;
                    rec.TransferStartedTick = tick.Value;
                    rec.LastTransferSendTick = tick.Value;
                    SendTransferMessage(
                        targetShard,
                        new ShardAuthorityTransfer(
                            ShardTransferMessageKind.Prepare,
                            netId,
                            ShardId,
                            targetShard,
                            rec.PendingTargetEpoch,
                            tick.Value,
                            rec.X,
                            rec.Y,
                            rec.Z,
                            rec.Vx,
                            rec.Vy,
                            rec.Vz,
                            rec.Sequence));
                }
                else if (Bounds.IsNearBorder(rec.X, rec.Z))
                {
                    ReplicateBorderProxies(rec, tick);
                }
            }
        }
    }

    private void StepOutgoingTransfer(EntityRecord rec, NetTick tick)
    {
        int elapsed = tick.Difference(new NetTick(rec.TransferStartedTick));
        if (elapsed >= TransferTimeoutTicks)
        {
            if (Directory.TryAbortTransfer(rec.NetId, ShardId, rec.PendingTargetEpoch, out ShardEntityLease lease))
            {
                rec.Epoch = lease.Epoch;
                rec.AuthoritativeShard = ShardId;
                rec.Role = ShardEntityRole.Authoritative;
                TransfersAborted++;
                SendTransferMessage(
                    rec.PendingTargetShard,
                    new ShardAuthorityTransfer(
                        ShardTransferMessageKind.Abort,
                        rec.NetId,
                        ShardId,
                        rec.PendingTargetShard,
                        rec.Epoch,
                        tick.Value,
                        0f,
                        0f,
                        0f,
                        0f,
                        0f,
                        0f,
                        rec.Sequence));
            }
            else if (lease.IsValid && lease.OwnerShard != ShardId)
            {
                // Prepare reached target and committed in Directory, but Accept was lost in transit.
                rec.Epoch = lease.Epoch;
                rec.AuthoritativeShard = lease.OwnerShard;
                rec.Role = ShardEntityRole.BorderProxy;
                TransfersCommittedOut++;
                SendTransferMessage(
                    lease.OwnerShard,
                    new ShardAuthorityTransfer(
                        ShardTransferMessageKind.Commit,
                        rec.NetId,
                        ShardId,
                        lease.OwnerShard,
                        lease.Epoch,
                        tick.Value,
                        0f,
                        0f,
                        0f,
                        0f,
                        0f,
                        0f,
                        rec.Sequence));
            }

            return;
        }

        // Retry Prepare every tick while awaiting Accept under packet loss.
        if (tick.Difference(new NetTick(rec.LastTransferSendTick)) >= 1)
        {
            rec.LastTransferSendTick = tick.Value;
            SendTransferMessage(
                rec.PendingTargetShard,
                new ShardAuthorityTransfer(
                    ShardTransferMessageKind.Prepare,
                    rec.NetId,
                    ShardId,
                    rec.PendingTargetShard,
                    rec.PendingTargetEpoch,
                    tick.Value,
                    rec.X,
                    rec.Y,
                    rec.Z,
                    rec.Vx,
                    rec.Vy,
                    rec.Vz,
                    rec.Sequence));
        }
    }

    private void ReplicateBorderProxies(EntityRecord rec, NetTick tick)
    {
        int neighborCount = Directory.FindBorderNeighborShards(rec.X, rec.Z, ShardId, ref _neighborScratch);
        for (int i = 0; i < neighborCount; i++)
        {
            ShardId neighbor = _neighborScratch[i];
            if (!_peers.ContainsKey(neighbor))
            {
                continue;
            }

            SendTransferMessage(
                neighbor,
                new ShardAuthorityTransfer(
                    ShardTransferMessageKind.ProxySync,
                    rec.NetId,
                    ShardId,
                    neighbor,
                    rec.Epoch,
                    tick.Value,
                    rec.X,
                    rec.Y,
                    rec.Z,
                    rec.Vx,
                    rec.Vy,
                    rec.Vz,
                    rec.Sequence));
        }
    }

    private void ProcessIncomingPeerMessages(NetTick tick)
    {
        foreach (PeerLink link in _peers.Values)
        {
            while (link.Transport.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind != NetTransportEventKind.Data)
                {
                    continue;
                }

                try
                {
                    if (ShardAuthorityTransfer.TryRead(ev.Packet.Payload, out ShardAuthorityTransfer msg))
                    {
                        HandleTransferMessage(in msg, tick);
                    }
                }
                finally
                {
                    ev.Packet.Release();
                }
            }
        }
    }

    private void HandleTransferMessage(in ShardAuthorityTransfer msg, NetTick tick)
    {
        switch (msg.Kind)
        {
            case ShardTransferMessageKind.Prepare:
                HandlePrepare(in msg, tick);
                break;
            case ShardTransferMessageKind.Accept:
                HandleAccept(in msg, tick);
                break;
            case ShardTransferMessageKind.Commit:
                HandleCommit(in msg);
                break;
            case ShardTransferMessageKind.Abort:
                HandleAbort(in msg);
                break;
            case ShardTransferMessageKind.ProxySync:
                HandleProxySync(in msg);
                break;
            case ShardTransferMessageKind.ProxyRemove:
                HandleProxyRemove(in msg);
                break;
        }
    }

    private void HandlePrepare(in ShardAuthorityTransfer msg, NetTick tick)
    {
        if (msg.TargetShard != ShardId)
        {
            return;
        }

        if (!Directory.TryCommitTransfer(msg.NetId, msg.SourceShard, ShardId, msg.Epoch, out ShardEntityLease lease))
        {
            return;
        }

        bool isNewAcceptance = true;
        if (!_entities.TryGetValue(msg.NetId, out EntityRecord? rec))
        {
            rec = new EntityRecord { NetId = msg.NetId };
            _entities[msg.NetId] = rec;
        }
        else if (rec.Epoch >= lease.Epoch)
        {
            // Duplicate/late Prepare for an epoch we already accepted (including while TransferringOut to epoch+1).
            // Never revert TransferringOut back to Authoritative; just re-ack Accept so the source can demote.
            isNewAcceptance = false;
        }

        if (isNewAcceptance)
        {
            rec.Role = ShardEntityRole.Authoritative;
            rec.AuthoritativeShard = ShardId;
            rec.Epoch = lease.Epoch;
            rec.X = msg.X;
            rec.Y = msg.Y;
            rec.Z = msg.Z;
            rec.Vx = msg.Vx;
            rec.Vy = msg.Vy;
            rec.Vz = msg.Vz;
            rec.Sequence = msg.Sequence;
            TransfersAcceptedIn++;
        }

        SendTransferMessage(
            msg.SourceShard,
            new ShardAuthorityTransfer(
                ShardTransferMessageKind.Accept,
                msg.NetId,
                msg.SourceShard,
                ShardId,
                lease.Epoch,
                tick.Value + 1u,
                0f,
                0f,
                0f,
                0f,
                0f,
                0f,
                rec.Sequence));
    }

    private void HandleAccept(in ShardAuthorityTransfer msg, NetTick tick)
    {
        if (msg.SourceShard != ShardId)
        {
            return;
        }

        if (!_entities.TryGetValue(msg.NetId, out EntityRecord? rec))
        {
            return;
        }

        if (rec.Role == ShardEntityRole.TransferringOut &&
            rec.PendingTargetShard == msg.TargetShard &&
            rec.PendingTargetEpoch == msg.Epoch)
        {
            rec.Role = ShardEntityRole.BorderProxy;
            rec.AuthoritativeShard = msg.TargetShard;
            rec.Epoch = msg.Epoch;
            TransfersCommittedOut++;
        }

        SendTransferMessage(
            msg.TargetShard,
            new ShardAuthorityTransfer(
                ShardTransferMessageKind.Commit,
                msg.NetId,
                ShardId,
                msg.TargetShard,
                msg.Epoch,
                tick.Value,
                0f,
                0f,
                0f,
                0f,
                0f,
                0f,
                rec.Sequence));
    }

    private static void HandleCommit(in ShardAuthorityTransfer msg)
    {
        _ = msg;
        // Authority was already atomically fenced on Accept; Commit confirms source demotion.
    }

    private void HandleAbort(in ShardAuthorityTransfer msg)
    {
        if (_entities.TryGetValue(msg.NetId, out EntityRecord? rec) &&
            rec.Role == ShardEntityRole.BorderProxy &&
            msg.Epoch > rec.Epoch)
        {
            rec.Epoch = msg.Epoch;
            rec.AuthoritativeShard = msg.SourceShard;
        }
    }

    private void HandleProxySync(in ShardAuthorityTransfer msg)
    {
        if (!Directory.TryGetLease(msg.NetId, out ShardEntityLease lease) ||
            lease.OwnerShard == ShardId ||
            msg.Epoch < lease.Epoch)
        {
            return;
        }

        if (!_entities.TryGetValue(msg.NetId, out EntityRecord? rec))
        {
            rec = new EntityRecord
            {
                NetId = msg.NetId,
                Role = ShardEntityRole.BorderProxy,
            };
            _entities[msg.NetId] = rec;
        }

        if (rec.Role == ShardEntityRole.Authoritative || rec.Role == ShardEntityRole.TransferringOut)
        {
            return;
        }

        if (msg.Epoch > rec.Epoch || (msg.Epoch == rec.Epoch && msg.Sequence >= rec.Sequence))
        {
            rec.Role = ShardEntityRole.BorderProxy;
            rec.AuthoritativeShard = msg.SourceShard;
            rec.Epoch = msg.Epoch;
            rec.X = msg.X;
            rec.Y = msg.Y;
            rec.Z = msg.Z;
            rec.Vx = msg.Vx;
            rec.Vy = msg.Vy;
            rec.Vz = msg.Vz;
            rec.Sequence = msg.Sequence;
        }
    }

    private void HandleProxyRemove(in ShardAuthorityTransfer msg)
    {
        if (_entities.TryGetValue(msg.NetId, out EntityRecord? rec) &&
            rec.Role == ShardEntityRole.BorderProxy &&
            msg.Epoch >= rec.Epoch)
        {
            _entities.Remove(msg.NetId);
        }
    }

    private void SendTransferMessage(ShardId targetShard, in ShardAuthorityTransfer msg)
    {
        if (!_peers.TryGetValue(targetShard, out PeerLink link))
        {
            return;
        }

        int len = msg.Write(_wireScratch);
        link.Transport.TrySend(link.ConnectionId, NetChannelKind.Control, _wireScratch.AsSpan(0, len));
    }

    private static ShardEntityState ToState(EntityRecord rec) =>
        new(
            rec.NetId,
            rec.AuthoritativeShard,
            rec.Epoch,
            rec.X,
            rec.Y,
            rec.Z,
            rec.Vx,
            rec.Vy,
            rec.Vz,
            rec.Sequence);

    private readonly record struct PeerLink(INetTransport Transport, NetConnectionId ConnectionId);

    private sealed class EntityRecord
    {
        public NetEntityId NetId;
        public ShardEntityRole Role;
        public ShardId AuthoritativeShard;
        public uint Epoch;
        public float X;
        public float Y;
        public float Z;
        public float Vx;
        public float Vy;
        public float Vz;
        public uint Sequence;
        public ShardId PendingTargetShard;
        public uint PendingTargetEpoch;
        public uint TransferStartedTick;
        public uint LastTransferSendTick;
    }
}
