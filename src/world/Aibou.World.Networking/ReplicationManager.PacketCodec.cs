using Aibou.Networking;
using Aibou.World;
using Aibou.Core.Jobs;

namespace Aibou.World.Networking;

public sealed partial class ReplicationManager
{
    /// <summary>
    /// Polls pending transport events, updates connection state, and applies received snapshots.
    /// </summary>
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
    /// Decodes a raw replication packet without throwing for malformed input.
    /// </summary>
    public bool DecodePacket(ReadOnlySpan<byte> payload, EntityWorld? world = null)
    {
        return DecodePacketInternal(payload, world, connSlot: -1, out _);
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
                        byte prevTomb = _clientDestroyedGen[netId.Index];
                        if (prevTomb == 0 || !IsGenerationAtOrBefore(netId.Generation, prevTomb))
                        {
                            _clientDestroyedGen[netId.Index] = netId.Generation;
                            _clientDestroyedTick[netId.Index] = header.Tick;
                        }
                        else if (prevTomb == netId.Generation &&
                                 new NetTick(header.Tick).IsNewerThan(new NetTick(_clientDestroyedTick[netId.Index])))
                        {
                            _clientDestroyedTick[netId.Index] = header.Tick;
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
                bool spawnedNew = false;

                if (world is not null)
                {
                    byte tomb = _clientDestroyedGen[netId.Index];
                    bool rejectedByTombstone = tomb != 0 && IsGenerationAtOrBefore(netId.Generation, tomb);

                    if (rejectedByTombstone &&
                        isCreate &&
                        netId.Generation == tomb &&
                        new NetTick(header.Tick).IsNewerThan(new NetTick(_clientDestroyedTick[netId.Index])))
                    {
                        // Legitimate scope re-entry of a still-alive entity at a strictly newer server tick.
                        rejectedByTombstone = false;
                        _clientDestroyedGen[netId.Index] = 0;
                    }

                    if (!rejectedByTombstone)
                    {
                        if (isCreate)
                        {
                            if (!EntityMap.TryGetEntity(netId, out targetEntity) || !world.IsAlive(targetEntity))
                            {
                                if (world.Registry.ActiveCount >= world.Registry.Capacity)
                                {
                                    PacketsDropped++;
                                    return false;
                                }

                                Entity spawned = world.Spawn();
                                targetEntity = spawned.Id;
                                spawnedNew = true;
                                if (!EntityMap.TryBind(netId, targetEntity, out EntityId evictedByNetSlot, out EntityId evictedByEntitySlot))
                                {
                                    world.Despawn(targetEntity);
                                    PacketsDropped++;
                                    return false;
                                }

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
                        if (spawnedNew && world is not null)
                        {
                            EntityMap.Unbind(netId);
                            if (world.IsAlive(targetEntity))
                            {
                                world.Despawn(targetEntity);
                            }
                        }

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
}
