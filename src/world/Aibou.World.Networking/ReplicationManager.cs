using Aibou.World;
using Aibou.Networking;

namespace Aibou.World.Networking;

/// <summary>
/// Implements the Iris-inspired replication pipeline: SoA component polling, per-connection spawn/despawn state machines, acknowledged baseline tracking, delta-against-baseline encoding with automatic loss recovery, and bounds-checked client snapshot application with zero steady-state allocations.
/// </summary>
public sealed class ReplicationManager
{
    private const byte FlagHasReplicationData = 1 << 0;
    private const byte FlagAckOnly = 1 << 1;

    private const byte OpEnd = 0;
    private const byte OpCreate = 1;
    private const byte OpUpdate = 2;
    private const byte OpDestroy = 3;

    private const byte ObjInvalid = 0;
    private const byte ObjWaitOnCreateAck = 1;
    private const byte ObjCreated = 2;
    private const byte ObjWaitOnDestroyAck = 3;

    private const int SentPacketRingSize = 512;
    private const int SentPacketRingMask = SentPacketRingSize - 1;
    private const int SentRecordRingCapacity = 32768;
    private const int SentRecordRingMask = SentRecordRingCapacity - 1;
    private const int MaxRecordsPerPacket = 512;
    private const int ResendTimeoutTicks = 20;

    private readonly INetComponentStore[] _stores;
    private readonly int _maxNetEntities;
    private readonly int _maxConnections;
    private readonly byte[] _sendBuffer;

    // Server-side network entity allocation & active list (flat arrays, 0 B steady-state).
    private readonly byte[] _netGenerations;
    private readonly int[] _freeNetIndices;
    private int _freeNetCount;
    private readonly NetEntityId[] _slotNetIds;
    private readonly bool[] _slotActive;
    private readonly bool[] _slotPendingDestroy;
    private readonly int[] _activeNetIndices;
    private readonly int[] _activePosByNetIndex;
    private int _activeObjectCount;

    // Per-connection state (server uses 0.._maxConnections-1; client uses slot 0).
    private readonly ConnectionState[] _connections;

    // Client-side per-netIndex destroyed-generation tombstones (0 = none) to reject stale reordered creates (B3).
    private readonly byte[] _clientDestroyedGen;

    /// <summary>
    /// Initializes a new instance of the <see cref="ReplicationManager"/> class.
    /// </summary>
    /// <param name="role">Whether this manager runs on the authoritative server or a client.</param>
    /// <param name="registry">The component registry defining the replicated schema and <see cref="NetComponentRegistry.ProtocolHash"/>.</param>
    /// <param name="maxNetEntities">The maximum number of simultaneously replicated network entities.</param>
    /// <param name="maxLocalEntities">The maximum number of host-local ECS entity slots.</param>
    /// <param name="maxConnections">The maximum number of concurrent peer connections.</param>
    /// <param name="maxPacketsPerTick">The maximum number of MTU packets emitted per connection per fixed tick.</param>
    public ReplicationManager(
        ReplicationRole role,
        NetComponentRegistry registry,
        int maxNetEntities = 2048,
        int maxLocalEntities = 131072,
        int maxConnections = 8,
        int maxPacketsPerTick = 16)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxNetEntities);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLocalEntities);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxConnections);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPacketsPerTick);

        Role = role;
        Registry = registry;
        _maxNetEntities = maxNetEntities;
        _maxConnections = maxConnections;
        MaxPacketsPerTick = maxPacketsPerTick;

        EntityMap = new NetEntityMap(maxNetEntities, maxLocalEntities);
        _stores = registry.CreateRuntimeStores(maxNetEntities, maxConnections, SentRecordRingCapacity);
        _sendBuffer = new byte[PacketBufferPool.SafePayloadBudget];

        _netGenerations = new byte[maxNetEntities];
        _freeNetIndices = new int[maxNetEntities];
        _slotNetIds = new NetEntityId[maxNetEntities];
        _slotActive = new bool[maxNetEntities];
        _slotPendingDestroy = new bool[maxNetEntities];
        _activeNetIndices = new int[maxNetEntities];
        _activePosByNetIndex = new int[maxNetEntities];
        Array.Fill(_activePosByNetIndex, -1);

        for (int i = 0; i < maxNetEntities; i++)
        {
            _netGenerations[i] = 1;
            _freeNetIndices[i] = maxNetEntities - 1 - i;
        }
        _freeNetCount = maxNetEntities;

        int compCount = System.Math.Max(1, _stores.Length);
        _connections = new ConnectionState[maxConnections];
        for (int i = 0; i < maxConnections; i++)
        {
            _connections[i] = new ConnectionState(maxNetEntities, compCount);
        }

        _clientDestroyedGen = new byte[maxNetEntities];
    }

    /// <summary>
    /// Gets whether this manager operates as a server or client.
    /// </summary>
    public ReplicationRole Role { get; }

    /// <summary>
    /// Gets the component registry used by this manager.
    /// </summary>
    public NetComponentRegistry Registry { get; }

    /// <summary>
    /// Gets the O(1) bidirectional <see cref="NetEntityId"/> to <see cref="EntityId"/> mapping table.
    /// </summary>
    public NetEntityMap EntityMap { get; }

    /// <summary>
    /// Gets or sets the maximum number of MTU-sized packets sent per connection during a single fixed tick.
    /// </summary>
    public int MaxPacketsPerTick { get; set; }

    /// <summary>
    /// Gets the number of currently replicated active entities on a server, or mapped entities on a client.
    /// </summary>
    public int ReplicatedEntityCount => Role == ReplicationRole.Server ? _activeObjectCount : EntityMap.Count;

    /// <summary>
    /// Gets the number of currently active peer connections tracked by this manager.
    /// </summary>
    public int ActiveConnectionCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < _connections.Length; i++)
            {
                if (_connections[i].Active) count++;
            }
            return count;
        }
    }

    /// <summary>
    /// Gets the total number of packets transmitted by this manager.
    /// </summary>
    public long PacketsSent { get; private set; }

    /// <summary>
    /// Gets the total number of valid packets processed by this manager.
    /// </summary>
    public long PacketsReceived { get; private set; }

    /// <summary>
    /// Gets the total number of malformed or protocol-mismatched packets dropped by this manager.
    /// </summary>
    public long PacketsDropped { get; private set; }

    /// <summary>
    /// Registers a server-side <see cref="EntityId"/> for replication and allocates a stable <see cref="NetEntityId"/>.
    /// </summary>
    /// <param name="entityId">The live server-side entity identifier.</param>
    /// <returns>The allocated <see cref="NetEntityId"/>.</returns>
    /// <exception cref="InvalidOperationException">Called on a client manager or entity capacity is exhausted.</exception>
    public NetEntityId Replicate(EntityId entityId)
    {
        if (Role != ReplicationRole.Server)
        {
            throw new InvalidOperationException("Only a Server ReplicationManager can allocate replicated entities.");
        }

        if (!entityId.IsValid)
        {
            throw new ArgumentException("EntityId must be valid.", nameof(entityId));
        }

        if (EntityMap.TryGetNetId(entityId, out NetEntityId existing))
        {
            return existing;
        }

        // B4: If entityId.SlotIndex is still mapped to an older EntityId generation, stop replicating that stale net slot first.
        if (EntityMap.TryGetNetIdByEntitySlot(entityId.SlotIndex, out NetEntityId staleNetId, out EntityId staleEntity) &&
            staleEntity != entityId)
        {
            StopReplicatingNetIndex(staleNetId.Index);
        }

        if (_freeNetCount == 0)
        {
            throw new InvalidOperationException("Maximum replicated entity capacity reached.");
        }

        int netIndex = _freeNetIndices[--_freeNetCount];
        byte generation = _netGenerations[netIndex];
        var netId = new NetEntityId(netIndex, generation);

        if (!EntityMap.TryBind(netId, entityId))
        {
            _freeNetIndices[_freeNetCount++] = netIndex;
            throw new InvalidOperationException("Failed to bind NetEntityId in NetEntityMap.");
        }

        _slotNetIds[netIndex] = netId;
        _slotActive[netIndex] = true;
        _slotPendingDestroy[netIndex] = false;
        _activePosByNetIndex[netIndex] = _activeObjectCount;
        _activeNetIndices[_activeObjectCount++] = netIndex;

        for (int s = 0; s < _stores.Length; s++)
        {
            _stores[s].ClearEntity(netIndex, _maxConnections);
        }

        for (int c = 0; c < _connections.Length; c++)
        {
            ConnectionState conn = _connections[c];
            if (!conn.Active) continue;
            conn.ObjectState[netIndex] = ObjWaitOnCreateAck;
            conn.ObjectInFlightCount[netIndex] = 0;
            conn.SetAllComponentsDirty(netIndex, _stores);
        }

        return netId;
    }

    /// <summary>
    /// Stops replicating <paramref name="entityId"/> and schedules reliable destroy replication to all active connections.
    /// The underlying <see cref="NetEntityId"/> slot is released only after every connection acknowledges destruction.
    /// </summary>
    /// <param name="entityId">The server-side entity identifier to stop replicating.</param>
    public void StopReplicating(EntityId entityId)
    {
        if (Role != ReplicationRole.Server)
        {
            return;
        }

        if (!EntityMap.TryGetNetId(entityId, out NetEntityId netId))
        {
            return;
        }

        StopReplicatingNetIndex(netId.Index);
    }

    internal void StopReplicatingNetIndex(int netIndex)
    {
        if (Role != ReplicationRole.Server || (uint)netIndex >= (uint)_maxNetEntities)
        {
            return;
        }

        if (!_slotActive[netIndex] || _slotPendingDestroy[netIndex])
        {
            return;
        }

        _slotPendingDestroy[netIndex] = true;
        EntityMap.Unbind(_slotNetIds[netIndex]);

        bool anyWaiting = false;
        for (int c = 0; c < _connections.Length; c++)
        {
            ConnectionState conn = _connections[c];
            if (!conn.Active) continue;

            byte state = conn.ObjectState[netIndex];
            if (state == ObjWaitOnCreateAck)
            {
                if (conn.ObjectInFlightCount[netIndex] > 0)
                {
                    // B3: Keep ObjectInFlightCount intact so OpDestroy waits until the in-flight OpCreate is acked or lost.
                    conn.ObjectState[netIndex] = ObjWaitOnDestroyAck;
                    anyWaiting = true;
                }
                else
                {
                    // Create was never transmitted to this connection.
                    conn.ObjectState[netIndex] = ObjInvalid;
                }
            }
            else if (state == ObjCreated)
            {
                conn.ObjectState[netIndex] = ObjWaitOnDestroyAck;
                anyWaiting = true;
            }
            else if (state == ObjWaitOnDestroyAck)
            {
                anyWaiting = true;
            }
        }

        if (!anyWaiting)
        {
            ReleaseNetSlot(netIndex);
        }
    }

    /// <summary>
    /// Polls all pending events from <paramref name="transport"/>, updating connection lifecycles, processing acknowledgments, and applying client snapshots into <paramref name="world"/>.
    /// </summary>
    /// <param name="transport">The network transport to poll.</param>
    /// <param name="world">The local <see cref="EntityWorld"/>.</param>
    public void ProcessTransportEvents(INetTransport transport, EntityWorld world)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(world);

        while (transport.TryPollEvent(out NetTransportEvent ev))
        {
            switch (ev.Kind)
            {
                case NetTransportEventKind.Connected:
                    OnConnected(ev.ConnectionId);
                    break;
                case NetTransportEventKind.Disconnected:
                    OnDisconnected(ev.ConnectionId);
                    break;
                case NetTransportEventKind.Data:
                    try
                    {
                        ProcessIncomingPacket(ev.ConnectionId, ev.Packet.Payload, world);
                    }
                    finally
                    {
                        ev.Packet.Release();
                    }
                    break;
            }
        }
    }

    /// <summary>
    /// Decodes a raw wire packet without throwing exceptions or allocating managed memory.
    /// Intended for both runtime packet handling and direct fuzz testing.
    /// </summary>
    /// <param name="payload">The raw packet bytes.</param>
    /// <param name="world">Optional <see cref="EntityWorld"/> to apply decoded entity operations into; pass <see langword="null"/> for validation/fuzzing only.</param>
    /// <returns><see langword="true"/> if the packet had a valid header, matching <see cref="NetComponentRegistry.ProtocolHash"/>, and well-formed payload; otherwise, <see langword="false"/>.</returns>
    public bool DecodePacket(ReadOnlySpan<byte> payload, EntityWorld? world = null)
    {
        return DecodePacketInternal(payload, world, connSlot: -1, out _);
    }

    /// <summary>
    /// Executes one server-side SoA poll of all replicated entities against <paramref name="world"/>, quantizing components and marking per-connection dirty masks.
    /// </summary>
    /// <param name="world">The authoritative server <see cref="EntityWorld"/>.</param>
    public void PollWorld(EntityWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (Role != ReplicationRole.Server)
        {
            return;
        }

        int storeCount = _stores.Length;
        for (int i = _activeObjectCount - 1; i >= 0; i--)
        {
            int netIndex = _activeNetIndices[i];
            if (_slotPendingDestroy[netIndex])
            {
                TryCompleteDestroy(netIndex);
                continue;
            }

            NetEntityId netId = _slotNetIds[netIndex];
            if (!EntityMap.TryGetEntity(netId, out EntityId entityId) || !world.IsAlive(entityId))
            {
                StopReplicatingNetIndex(netIndex);
                continue;
            }

            for (int s = 0; s < storeCount; s++)
            {
                if (_stores[s].PollEntity(world, entityId, netIndex, out ulong changedMask) && changedMask != 0UL)
                {
                    for (int c = 0; c < _connections.Length; c++)
                    {
                        ConnectionState conn = _connections[c];
                        if (!conn.Active) continue;
                        if (conn.ObjectState[netIndex] is ObjCreated or ObjWaitOnCreateAck)
                        {
                            conn.PendingDirtyMask[netIndex * storeCount + s] |= changedMask;
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// Flushes replication work for <paramref name="tick"/>: on a server, polls <paramref name="world"/> and emits delta snapshot packets; on a client, emits acknowledgment packets.
    /// </summary>
    /// <param name="world">The local <see cref="EntityWorld"/>.</param>
    /// <param name="transport">The transport used to transmit packets.</param>
    /// <param name="tick">The current authoritative simulation tick.</param>
    public void FlushTick(EntityWorld world, INetTransport transport, NetTick tick)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(transport);

        if (Role == ReplicationRole.Server)
        {
            PollWorld(world);
            for (int c = 0; c < _connections.Length; c++)
            {
                ConnectionState conn = _connections[c];
                if (!conn.Active) continue;
                WriteServerPacketsForConnection(c, conn, transport, tick);
            }
        }
        else
        {
            ConnectionState clientConn = _connections[0];
            if (clientConn.Active && clientConn.NeedsAckSend)
            {
                SendClientAckPacket(clientConn, transport, tick);
            }
        }
    }

    private void OnConnected(NetConnectionId connectionId)
    {
        if (!connectionId.IsValid) return;

        int slot = FindConnectionSlot(connectionId);
        if (slot >= 0) return;

        if (Role == ReplicationRole.Client)
        {
            slot = 0;
        }
        else
        {
            for (int i = 0; i < _connections.Length; i++)
            {
                if (!_connections[i].Active)
                {
                    slot = i;
                    break;
                }
            }
        }

        if (slot < 0) return;

        ConnectionState conn = _connections[slot];
        conn.Reset(connectionId);

        for (int s = 0; s < _stores.Length; s++)
        {
            _stores[s].ClearConnection(slot, _maxNetEntities);
        }

        if (Role == ReplicationRole.Server)
        {
            for (int i = 0; i < _activeObjectCount; i++)
            {
                int netIndex = _activeNetIndices[i];
                if (_slotPendingDestroy[netIndex]) continue;
                conn.ObjectState[netIndex] = ObjWaitOnCreateAck;
                conn.ObjectInFlightCount[netIndex] = 0;
                conn.SetAllComponentsDirty(netIndex, _stores);
            }
        }
    }

    private void OnDisconnected(NetConnectionId connectionId)
    {
        int slot = FindConnectionSlot(connectionId);
        if (slot < 0) return;

        _connections[slot].Clear();
        for (int s = 0; s < _stores.Length; s++)
        {
            _stores[s].ClearConnection(slot, _maxNetEntities);
        }

        if (Role == ReplicationRole.Server)
        {
            for (int i = _activeObjectCount - 1; i >= 0; i--)
            {
                int netIndex = _activeNetIndices[i];
                if (_slotPendingDestroy[netIndex])
                {
                    TryCompleteDestroy(netIndex);
                }
            }
        }
    }

    private void ProcessIncomingPacket(NetConnectionId connectionId, ReadOnlySpan<byte> payload, EntityWorld world)
    {
        int connSlot = FindConnectionSlot(connectionId);
        if (connSlot < 0)
        {
            OnConnected(connectionId);
            connSlot = FindConnectionSlot(connectionId);
            if (connSlot < 0)
            {
                PacketsDropped++;
                return;
            }
        }

        if (!DecodePacketInternal(payload, Role == ReplicationRole.Client ? world : null, connSlot, out NetPacketHeader header))
        {
            return;
        }

        ConnectionState conn = _connections[connSlot];
        UpdateRemoteAckWindow(conn, header.Sequence);
        conn.NeedsAckSend = true;

        if (Role == ReplicationRole.Server)
        {
            ProcessServerAcks(connSlot, conn, header.Ack, header.AckBits);
        }
    }

    private bool DecodePacketInternal(
        ReadOnlySpan<byte> payload,
        EntityWorld? world,
        int connSlot,
        out NetPacketHeader header)
    {
        var reader = new NetBitReader(payload);
        if (!NetPacketHeader.TryRead(ref reader, out header) ||
            header.ProtocolHash != Registry.ProtocolHash)
        {
            PacketsDropped++;
            return false;
        }

        if ((header.Flags & FlagHasReplicationData) != 0)
        {
            int storeCount = _stores.Length;
            while (true)
            {
                if (!reader.TryReadBits(2, out ulong opBits))
                {
                    PacketsDropped++;
                    return false;
                }

                byte op = (byte)opBits;
                if (op == OpEnd)
                {
                    break;
                }

                if (!reader.TryReadUInt32(out uint rawNetId))
                {
                    PacketsDropped++;
                    return false;
                }

                NetEntityId netId = NetEntityId.FromRawValue(rawNetId);
                if (!netId.IsValid || netId.Index >= _maxNetEntities)
                {
                    PacketsDropped++;
                    return false;
                }

                if (op == OpDestroy)
                {
                    if (world is not null)
                    {
                        // B3: Record destroyed generation tombstone to reject any stale reordered create.
                        byte prevTomb = _clientDestroyedGen[netId.Index];
                        if (prevTomb == 0 || !IsGenerationAtOrBefore(netId.Generation, prevTomb))
                        {
                            _clientDestroyedGen[netId.Index] = netId.Generation;
                        }

                        if (EntityMap.TryGetEntity(netId, out EntityId existingLocal))
                        {
                            EntityMap.Unbind(netId);
                            world.Despawn(existingLocal);
                            ClearClientFieldOrderForNetIndex(netId.Index);
                        }
                    }
                    continue;
                }

                ulong compMask = 0;
                if (storeCount > 0 && !reader.TryReadBits(storeCount, out compMask))
                {
                    PacketsDropped++;
                    return false;
                }

                bool isCreate = op == OpCreate;
                EntityId targetEntity = EntityId.Invalid;
                bool applyToWorld = false;

                if (world is not null)
                {
                    byte tomb = _clientDestroyedGen[netId.Index];
                    bool rejectedByTombstone = tomb != 0 && IsGenerationAtOrBefore(netId.Generation, tomb);

                    if (!rejectedByTombstone)
                    {
                        if (isCreate)
                        {
                            if (!EntityMap.TryGetEntity(netId, out targetEntity) || !world.IsAlive(targetEntity))
                            {
                                Entity spawned = world.Spawn();
                                targetEntity = spawned.Id;
                                EntityMap.TryBind(netId, targetEntity, out EntityId evictedByNetSlot, out EntityId evictedByEntitySlot);

                                // B3: Despawn any stale local entity evicted from EntityMap so zero ghosts can ever remain.
                                if (evictedByNetSlot.IsValid && evictedByNetSlot != targetEntity && world.IsAlive(evictedByNetSlot))
                                {
                                    world.Despawn(evictedByNetSlot);
                                }

                                if (evictedByEntitySlot.IsValid && evictedByEntitySlot != targetEntity && world.IsAlive(evictedByEntitySlot))
                                {
                                    world.Despawn(evictedByEntitySlot);
                                }

                                ClearClientFieldOrderForNetIndex(netId.Index);
                            }

                            applyToWorld = true;
                        }
                        else if (EntityMap.TryGetEntity(netId, out targetEntity) && world.IsAlive(targetEntity))
                        {
                            applyToWorld = true;
                        }
                    }
                }

                for (int s = 0; s < storeCount; s++)
                {
                    if ((compMask & (1UL << s)) == 0) continue;
                    if (!_stores[s].TryReadAndApply(
                            ref reader,
                            applyToWorld ? world : null,
                            targetEntity,
                            netId.Index,
                            isCreate,
                            header.Tick,
                            header.Sequence))
                    {
                        PacketsDropped++;
                        return false;
                    }
                }
            }
        }

        if (reader.HasError)
        {
            PacketsDropped++;
            return false;
        }

        _ = connSlot;
        PacketsReceived++;
        return true;
    }

    private void WriteServerPacketsForConnection(int connSlot, ConnectionState conn, INetTransport transport, NetTick tick)
    {
        ExpireTimedOutPackets(connSlot, conn, tick);

        int storeCount = _stores.Length;
        int packetsWritten = 0;
        int totalObjects = _activeObjectCount;
        if (totalObjects == 0)
        {
            return;
        }

        int scannedTotal = 0;
        while (packetsWritten < MaxPacketsPerTick && scannedTotal < totalObjects)
        {
            long nextPacketSeq = conn.NextPacketSeq;
            ushort seq = unchecked((ushort)nextPacketSeq);
            int sentPacketSlot = (int)(nextPacketSeq & SentPacketRingMask);
            if (conn.SentPackets[sentPacketSlot].Active)
            {
                MarkPacketLost(connSlot, conn, ref conn.SentPackets[sentPacketSlot]);
            }

            // B5: Force-expire oldest pending packets if free record capacity is insufficient so active records are NEVER overwritten.
            while ((conn.SentRecordHead - conn.SentRecordTail) > SentRecordRingCapacity - MaxRecordsPerPacket &&
                   conn.OldestUnreclaimedPacketSeq < conn.NextPacketSeq)
            {
                int oldestSlot = (int)(conn.OldestUnreclaimedPacketSeq & SentPacketRingMask);
                if (conn.SentPackets[oldestSlot].Active)
                {
                    MarkPacketLost(connSlot, conn, ref conn.SentPackets[oldestSlot]);
                }
                else
                {
                    ReclaimSentRecordTail(conn);
                }
            }

            var writer = new NetBitWriter(_sendBuffer);
            var header = new NetPacketHeader(
                Registry.ProtocolHash,
                seq,
                conn.RemoteSequence,
                conn.RemoteAckBits,
                tick.Value,
                FlagHasReplicationData);
            header.Write(ref writer);

            long recordStart = conn.SentRecordHead;
            int recordCount = 0;
            int maxObjectsInPacket = 0;

            while (scannedTotal < totalObjects)
            {
                if ((recordStart + recordCount - conn.SentRecordTail) >= SentRecordRingCapacity)
                {
                    break;
                }

                if (conn.ObjectCursor >= totalObjects)
                {
                    conn.ObjectCursor = 0;
                }

                int netIndex = _activeNetIndices[conn.ObjectCursor];
                byte objState = conn.ObjectState[netIndex];

                if (objState == ObjInvalid)
                {
                    conn.ObjectCursor++;
                    scannedTotal++;
                    continue;
                }

                bool needsWrite = false;
                byte op = OpEnd;
                ulong compMaskToSend = 0;

                if (objState == ObjWaitOnCreateAck)
                {
                    if (conn.ObjectInFlightCount[netIndex] == 0)
                    {
                        needsWrite = true;
                        op = OpCreate;
                        compMaskToSend = storeCount == 0 ? 0UL : (storeCount == 64 ? ulong.MaxValue : (1UL << storeCount) - 1UL);
                    }
                }
                else if (objState == ObjWaitOnDestroyAck)
                {
                    // B3 + B5: Never transmit OpDestroy while any prior packet (especially OpCreate) is still in flight.
                    if (conn.ObjectInFlightCount[netIndex] == 0)
                    {
                        needsWrite = true;
                        op = OpDestroy;
                    }
                }
                else if (objState == ObjCreated)
                {
                    for (int s = 0; s < storeCount; s++)
                    {
                        if (conn.PendingDirtyMask[netIndex * storeCount + s] != 0UL)
                        {
                            compMaskToSend |= 1UL << s;
                        }
                    }

                    if (compMaskToSend != 0UL)
                    {
                        needsWrite = true;
                        op = OpUpdate;
                    }
                }

                if (!needsWrite)
                {
                    conn.ObjectCursor++;
                    scannedTotal++;
                    continue;
                }

                // Reserve 2 bits for OpEnd terminator when checking MTU budget.
                NetBitWriterMark mark = writer.Mark();
                int snapshotSlot = (int)((recordStart + recordCount) & SentRecordRingMask);

                writer.WriteBits(op, 2);
                writer.WriteUInt32(_slotNetIds[netIndex].RawValue);

                if (op is OpCreate or OpUpdate)
                {
                    if (storeCount > 0)
                    {
                        writer.WriteBits(compMaskToSend, storeCount);
                    }

                    for (int s = 0; s < storeCount; s++)
                    {
                        if ((compMaskToSend & (1UL << s)) == 0) continue;
                        ulong changeMask = op == OpCreate
                            ? _stores[s].FullFieldMask
                            : conn.PendingDirtyMask[netIndex * storeCount + s];
                        ulong sentFieldMask = _stores[s].WriteComponent(
                            ref writer,
                            connSlot,
                            netIndex,
                            op == OpCreate,
                            changeMask,
                            snapshotSlot);
                        conn.SentFieldMasks[snapshotSlot * storeCount + s] = sentFieldMask;
                    }
                }

                if (writer.Overflowed || writer.RemainingBits < 2)
                {
                    writer.Rewind(mark);
                    if (maxObjectsInPacket == 0)
                    {
                        // Single object exceeded MTU; skip to avoid infinite loop.
                        conn.ObjectCursor++;
                        scannedTotal++;
                    }
                    break;
                }

                conn.SentRecords[snapshotSlot] = new SentObjectRecord(
                    seq,
                    netIndex,
                    _slotNetIds[netIndex].Generation,
                    op,
                    (uint)compMaskToSend,
                    snapshotSlot);
                recordCount++;
                maxObjectsInPacket++;
                conn.ObjectInFlightCount[netIndex]++;

                if (op is OpUpdate or OpCreate)
                {
                    for (int s = 0; s < storeCount; s++)
                    {
                        if ((compMaskToSend & (1UL << s)) != 0)
                        {
                            conn.PendingDirtyMask[netIndex * storeCount + s] = 0UL;
                        }
                    }
                }

                conn.ObjectCursor++;
                scannedTotal++;
            }

            if (recordCount == 0)
            {
                break;
            }

            writer.WriteBits(OpEnd, 2);
            int byteLength = writer.Flush();

            conn.NextPacketSeq = nextPacketSeq + 1;
            conn.LocalSequence = seq;
            conn.SentRecordHead = recordStart + recordCount;
            conn.SentPackets[sentPacketSlot] = new SentPacketRecord(
                active: true,
                sequence: seq,
                sentAtTick: tick.Value,
                recordStart: recordStart,
                recordCount: recordCount);

            if (transport.TrySend(conn.ConnectionId, NetChannelKind.Unreliable, _sendBuffer.AsSpan(0, byteLength)))
            {
                PacketsSent++;
            }

            packetsWritten++;
        }
    }

    private void SendClientAckPacket(ConnectionState conn, INetTransport transport, NetTick tick)
    {
        ushort seq = ++conn.LocalSequence;
        var writer = new NetBitWriter(_sendBuffer);
        var header = new NetPacketHeader(
            Registry.ProtocolHash,
            seq,
            conn.RemoteSequence,
            conn.RemoteAckBits,
            tick.Value,
            FlagAckOnly);
        header.Write(ref writer);
        int byteLength = writer.Flush();

        if (transport.TrySend(conn.ConnectionId, NetChannelKind.Control, _sendBuffer.AsSpan(0, byteLength)))
        {
            PacketsSent++;
            conn.NeedsAckSend = false;
        }
    }

    private void ProcessServerAcks(int connSlot, ConnectionState conn, ushort ack, uint ackBits)
    {
        for (int i = 0; i < SentPacketRingSize; i++)
        {
            ref SentPacketRecord rec = ref conn.SentPackets[i];
            if (!rec.Active) continue;

            int diff = SequenceDiff(ack, rec.Sequence);
            if (diff == 0 || (diff > 0 && diff <= 32 && (ackBits & (1u << (diff - 1))) != 0))
            {
                AckPacket(connSlot, conn, ref rec);
            }
            else if (diff > 32)
            {
                MarkPacketLost(connSlot, conn, ref rec);
            }
        }
    }

    private void ExpireTimedOutPackets(int connSlot, ConnectionState conn, NetTick currentTick)
    {
        for (int i = 0; i < SentPacketRingSize; i++)
        {
            ref SentPacketRecord rec = ref conn.SentPackets[i];
            if (!rec.Active) continue;

            if (currentTick.Difference(new NetTick(rec.SentAtTick)) >= ResendTimeoutTicks)
            {
                MarkPacketLost(connSlot, conn, ref rec);
            }
        }
    }

    private void AckPacket(int connSlot, ConnectionState conn, ref SentPacketRecord rec)
    {
        rec.Active = false;
        int storeCount = _stores.Length;

        for (int r = 0; r < rec.RecordCount; r++)
        {
            SentObjectRecord objRec = conn.SentRecords[(int)((rec.RecordStart + r) & SentRecordRingMask)];
            if (objRec.Sequence != rec.Sequence)
            {
                continue;
            }

            int netIndex = objRec.NetIndex;
            if (!_slotActive[netIndex] || _slotNetIds[netIndex].Generation != objRec.Generation)
            {
                continue;
            }

            if (conn.ObjectInFlightCount[netIndex] > 0)
            {
                conn.ObjectInFlightCount[netIndex]--;
            }

            if (objRec.Op == OpDestroy)
            {
                if (conn.ObjectState[netIndex] == ObjWaitOnDestroyAck)
                {
                    conn.ObjectState[netIndex] = ObjInvalid;
                    if (_slotPendingDestroy[netIndex])
                    {
                        TryCompleteDestroy(netIndex);
                    }
                }
                continue;
            }

            if (objRec.Op == OpCreate && conn.ObjectState[netIndex] == ObjWaitOnCreateAck)
            {
                conn.ObjectState[netIndex] = ObjCreated;
            }

            // B1: Merge ONLY the fields in SentFieldMask into the acked baseline (never overwrite un-sent fields).
            for (int s = 0; s < storeCount; s++)
            {
                if ((objRec.ComponentMask & (1u << s)) != 0)
                {
                    ulong sentFieldMask = conn.SentFieldMasks[objRec.SnapshotSlot * storeCount + s];
                    _stores[s].PromoteBaselineFromSent(connSlot, netIndex, objRec.SnapshotSlot, sentFieldMask);
                }
            }
        }

        ReclaimSentRecordTail(conn);
    }

    private void MarkPacketLost(int connSlot, ConnectionState conn, ref SentPacketRecord rec)
    {
        rec.Active = false;
        int storeCount = _stores.Length;

        for (int r = 0; r < rec.RecordCount; r++)
        {
            SentObjectRecord objRec = conn.SentRecords[(int)((rec.RecordStart + r) & SentRecordRingMask)];
            if (objRec.Sequence != rec.Sequence)
            {
                continue;
            }

            int netIndex = objRec.NetIndex;
            if (!_slotActive[netIndex] || _slotNetIds[netIndex].Generation != objRec.Generation)
            {
                continue;
            }

            if (conn.ObjectInFlightCount[netIndex] > 0)
            {
                conn.ObjectInFlightCount[netIndex]--;
            }

            // B1: Iris-semantics partial-field loss recovery — OR exact SentFieldMask directly back into PendingDirtyMask.
            if (objRec.Op == OpUpdate && conn.ObjectState[netIndex] == ObjCreated)
            {
                for (int s = 0; s < storeCount; s++)
                {
                    if ((objRec.ComponentMask & (1u << s)) != 0)
                    {
                        conn.PendingDirtyMask[netIndex * storeCount + s] |=
                            conn.SentFieldMasks[objRec.SnapshotSlot * storeCount + s];
                    }
                }
            }
        }

        ReclaimSentRecordTail(conn);
    }

    private static void ReclaimSentRecordTail(ConnectionState conn)
    {
        while (conn.OldestUnreclaimedPacketSeq < conn.NextPacketSeq)
        {
            int slot = (int)(conn.OldestUnreclaimedPacketSeq & SentPacketRingMask);
            if (conn.SentPackets[slot].Active)
            {
                break;
            }
            conn.OldestUnreclaimedPacketSeq++;
        }

        if (conn.OldestUnreclaimedPacketSeq < conn.NextPacketSeq)
        {
            int oldestSlot = (int)(conn.OldestUnreclaimedPacketSeq & SentPacketRingMask);
            conn.SentRecordTail = conn.SentPackets[oldestSlot].RecordStart;
        }
        else
        {
            conn.SentRecordTail = conn.SentRecordHead;
        }
    }

    private void ClearClientFieldOrderForNetIndex(int netIndex)
    {
        for (int s = 0; s < _stores.Length; s++)
        {
            _stores[s].ClearClientFieldOrder(netIndex);
        }
    }

    private static bool IsGenerationAtOrBefore(byte candidate, byte tombstone)
    {
        if (candidate == tombstone)
        {
            return true;
        }

        // Generations cycle 1..255 (skipping 0); forward distance 1..127 is newer, >=128 is older.
        int forwardDist = candidate >= tombstone
            ? candidate - tombstone
            : (255 - tombstone) + candidate;
        return forwardDist >= 128;
    }

    private void TryCompleteDestroy(int netIndex)
    {
        for (int c = 0; c < _connections.Length; c++)
        {
            if (_connections[c].Active && _connections[c].ObjectState[netIndex] != ObjInvalid)
            {
                return;
            }
        }

        ReleaseNetSlot(netIndex);
    }

    private void ReleaseNetSlot(int netIndex)
    {
        if (!_slotActive[netIndex]) return;

        _slotActive[netIndex] = false;
        _slotPendingDestroy[netIndex] = false;
        _slotNetIds[netIndex] = NetEntityId.Invalid;

        int pos = _activePosByNetIndex[netIndex];
        if (pos >= 0)
        {
            int lastPos = --_activeObjectCount;
            if (pos != lastPos)
            {
                int movedNetIndex = _activeNetIndices[lastPos];
                _activeNetIndices[pos] = movedNetIndex;
                _activePosByNetIndex[movedNetIndex] = pos;
            }
            _activePosByNetIndex[netIndex] = -1;
        }

        for (int s = 0; s < _stores.Length; s++)
        {
            _stores[s].ClearEntity(netIndex, _maxConnections);
        }

        byte nextGen = unchecked((byte)(_netGenerations[netIndex] + 1));
        if (nextGen == 0) nextGen = 1;
        _netGenerations[netIndex] = nextGen;
        _freeNetIndices[_freeNetCount++] = netIndex;
    }

    private int FindConnectionSlot(NetConnectionId connectionId)
    {
        for (int i = 0; i < _connections.Length; i++)
        {
            if (_connections[i].Active && _connections[i].ConnectionId == connectionId)
            {
                return i;
            }
        }

        return -1;
    }

    private static void UpdateRemoteAckWindow(ConnectionState conn, ushort remoteSeq)
    {
        if (!conn.HasRemoteSequence)
        {
            conn.HasRemoteSequence = true;
            conn.RemoteSequence = remoteSeq;
            conn.RemoteAckBits = 0;
            return;
        }

        int diff = SequenceDiff(remoteSeq, conn.RemoteSequence);
        if (diff > 0)
        {
            if (diff <= 32)
            {
                conn.RemoteAckBits = (conn.RemoteAckBits << diff) | (1u << (diff - 1));
            }
            else
            {
                conn.RemoteAckBits = 0;
            }

            conn.RemoteSequence = remoteSeq;
        }
        else if (diff < 0)
        {
            int back = -diff;
            if (back <= 32)
            {
                conn.RemoteAckBits |= 1u << (back - 1);
            }
        }
    }

    private static int SequenceDiff(ushort a, ushort b) => unchecked((short)(a - b));

    private struct SentPacketRecord(bool active, ushort sequence, uint sentAtTick, long recordStart, int recordCount)
    {
        public bool Active = active;
        public ushort Sequence = sequence;
        public uint SentAtTick = sentAtTick;
        public long RecordStart = recordStart;
        public int RecordCount = recordCount;
    }

    private readonly struct SentObjectRecord(ushort sequence, int netIndex, byte generation, byte op, uint componentMask, int snapshotSlot)
    {
        public readonly ushort Sequence = sequence;
        public readonly int NetIndex = netIndex;
        public readonly byte Generation = generation;
        public readonly byte Op = op;
        public readonly uint ComponentMask = componentMask;
        public readonly int SnapshotSlot = snapshotSlot;
    }

    private sealed class ConnectionState
    {
        public bool Active;
        public NetConnectionId ConnectionId;
        public ushort LocalSequence;
        public long NextPacketSeq = 1;
        public long OldestUnreclaimedPacketSeq = 1;
        public ushort RemoteSequence;
        public uint RemoteAckBits;
        public bool HasRemoteSequence;
        public bool NeedsAckSend;
        public int ObjectCursor;
        public long SentRecordHead;
        public long SentRecordTail;

        public readonly byte[] ObjectState;
        public readonly int[] ObjectInFlightCount;
        public readonly ulong[] PendingDirtyMask;
        public readonly SentPacketRecord[] SentPackets;
        public readonly SentObjectRecord[] SentRecords;
        public readonly ulong[] SentFieldMasks;

        public ConnectionState(int maxNetEntities, int componentCount)
        {
            ObjectState = new byte[maxNetEntities];
            ObjectInFlightCount = new int[maxNetEntities];
            PendingDirtyMask = new ulong[maxNetEntities * componentCount];
            SentPackets = new SentPacketRecord[SentPacketRingSize];
            SentRecords = new SentObjectRecord[SentRecordRingCapacity];
            SentFieldMasks = new ulong[SentRecordRingCapacity * componentCount];
        }

        public void Reset(NetConnectionId connectionId)
        {
            Clear();
            Active = true;
            ConnectionId = connectionId;
        }

        public void Clear()
        {
            Active = false;
            ConnectionId = NetConnectionId.Invalid;
            LocalSequence = 0;
            NextPacketSeq = 1;
            OldestUnreclaimedPacketSeq = 1;
            RemoteSequence = 0;
            RemoteAckBits = 0;
            HasRemoteSequence = false;
            NeedsAckSend = false;
            ObjectCursor = 0;
            SentRecordHead = 0;
            SentRecordTail = 0;

            Array.Clear(ObjectState, 0, ObjectState.Length);
            Array.Clear(ObjectInFlightCount, 0, ObjectInFlightCount.Length);
            Array.Clear(PendingDirtyMask, 0, PendingDirtyMask.Length);
            Array.Clear(SentPackets, 0, SentPackets.Length);
            Array.Clear(SentRecords, 0, SentRecords.Length);
            Array.Clear(SentFieldMasks, 0, SentFieldMasks.Length);
        }

        public void SetAllComponentsDirty(int netIndex, INetComponentStore[] stores)
        {
            int count = stores.Length;
            int baseIdx = netIndex * count;
            for (int s = 0; s < count; s++)
            {
                PendingDirtyMask[baseIdx + s] = stores[s].FullFieldMask;
            }
        }
    }
}
