using Aibou.Core.Jobs;
using Aibou.Networking;
using Aibou.World;

namespace Aibou.World.Networking;

public sealed partial class ReplicationManager
{
    private void SyncObjectDirtyFromStoreVersions(ConnectionState conn, int denseIdx, int netIndex, int storeCount, uint currentTick)
    {
        byte state = conn.Objects.ObjectState[denseIdx];
        if (state is not (ObjCreated or ObjWaitOnCreateAck))
        {
            return;
        }

        int baseIdx = denseIdx * System.Math.Max(1, storeCount);
        bool anyDirty = false;
        for (int s = 0; s < storeCount; s++)
        {
            uint storeVer = _stores[s].GetCurrentVersion(netIndex);
            if (storeVer != conn.Objects.LastSeenVersion[baseIdx + s])
            {
                conn.Objects.LastSeenVersion[baseIdx + s] = storeVer;
                ulong diff = _stores[s].ComputeMaskAgainstAckedBaseline(conn.SlotIndex, netIndex);
                if (diff != 0UL || storeVer == 0u)
                {
                    conn.Objects.PendingDirtyMask[baseIdx + s] |= diff != 0UL ? diff : _stores[s].FullFieldMask;
                    anyDirty = true;
                }
            }
        }

        if (anyDirty && conn.Objects.DirtySinceTick[denseIdx] == 0u)
        {
            conn.Objects.DirtySinceTick[denseIdx] = currentTick == 0u ? 1u : currentTick;
        }
    }
    private static bool NeedsObjectWrite(ConnectionState conn, int denseIdx, int storeCount)
    {
        byte state = conn.Objects.ObjectState[denseIdx];
        if (state is ObjWaitOnCreateAck or ObjWaitOnDestroyAck)
        {
            return conn.Objects.ObjectInFlightCount[denseIdx] == 0;
        }

        if (state == ObjCreated)
        {
            int maskBase = denseIdx * System.Math.Max(1, storeCount);
            for (int s = 0; s < storeCount; s++)
            {
                if (conn.Objects.PendingDirtyMask[maskBase + s] != 0UL)
                {
                    return true;
                }
            }
        }

        return false;
    }
    private void SendClientAckPacket(ConnectionState conn, INetTransport transport, NetTick tick)
    {
        ushort seq = ++conn.LocalSequence;
        byte[] buf = conn.PreparedBuffers[0];
        var writer = new NetBitWriter(buf);
        var header = new NetPacketHeader(
            Registry.ProtocolHash,
            seq,
            conn.RemoteSequence,
            conn.RemoteAckBits,
            tick.Value,
            FlagAckOnly);
        header.Write(ref writer);
        int byteLength = writer.Flush();

        if (TrySendSerializedPacket(
                transport,
                conn.ConnectionId,
                NetChannelKind.Control,
                buf.AsSpan(0, byteLength),
                out int wireLength))
        {
            PacketsSent++;
            TotalBytesSent += wireLength;
            conn.NeedsAckSend = false;
        }
    }
    private void ProcessServerAcks(int connSlot, ConnectionState conn, ushort ack, uint ackBits)
    {
        for (long seq = conn.OldestUnreclaimedPacketSeq; seq < conn.NextPacketSeq; seq++)
        {
            int slot = (int)(seq & _sentPacketRingMask);
            ref SentPacketRecord rec = ref conn.SentPackets[slot];
            if (!rec.Active)
            {
                continue;
            }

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
        for (long seq = conn.OldestUnreclaimedPacketSeq; seq < conn.NextPacketSeq; seq++)
        {
            int slot = (int)(seq & _sentPacketRingMask);
            ref SentPacketRecord rec = ref conn.SentPackets[slot];
            if (!rec.Active)
            {
                continue;
            }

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
        int stride = System.Math.Max(1, storeCount);

        for (int r = 0; r < rec.RecordCount; r++)
        {
            SentObjectRecord objRec = conn.SentRecords[(int)((rec.RecordStart + r) & _sentRecordRingMask)];
            if (objRec.Sequence != rec.Sequence)
            {
                continue;
            }

            int netIndex = objRec.NetIndex;
            if (!_slotActive[netIndex] || _slotNetIds[netIndex].Generation != objRec.Generation)
            {
                continue;
            }

            int denseIdx = conn.Objects.FindDenseIndex(netIndex);
            if (denseIdx < 0)
            {
                continue;
            }

            if (conn.Objects.ObjectInFlightCount[denseIdx] > 0)
            {
                conn.Objects.ObjectInFlightCount[denseIdx]--;
            }

            if (objRec.Op == OpDestroy)
            {
                if (conn.Objects.ObjectState[denseIdx] == ObjWaitOnDestroyAck)
                {
                    long latency = System.Math.Max(0L, (long)unchecked(_lastServerTick - conn.Objects.StateEnteredTick[denseIdx]));
                    _destroyAckCount++;
                    _totalDestroyLatencyTicks += latency;
                    if (latency > _maxDestroyLatencyTicks)
                    {
                        _maxDestroyLatencyTicks = latency;
                    }

                    conn.Objects.RemoveAtDense(denseIdx);
                    PriorityAccumulator?.Remove(connSlot, netIndex);
                    if (_slotPendingDestroy[netIndex])
                    {
                        if (--_pendingDestroyRefCount[netIndex] <= 0)
                        {
                            _pendingDestroyRefCount[netIndex] = 0;
                            ReleaseNetSlot(netIndex);
                        }
                    }
                }
                continue;
            }

            if (objRec.Op == OpCreate && conn.Objects.ObjectState[denseIdx] == ObjWaitOnCreateAck)
            {
                long latency = System.Math.Max(0L, (long)unchecked(_lastServerTick - conn.Objects.StateEnteredTick[denseIdx]));
                _spawnAckCount++;
                _totalSpawnLatencyTicks += latency;
                if (latency > _maxSpawnLatencyTicks)
                {
                    _maxSpawnLatencyTicks = latency;
                }

                conn.Objects.ObjectState[denseIdx] = ObjCreated;
            }

            for (int s = 0; s < storeCount; s++)
            {
                if ((objRec.ComponentMask & (1u << s)) != 0)
                {
                    ulong sentFieldMask = conn.SentFieldMasks[(objRec.SnapshotSlot * stride) + s];
                    _stores[s].PromoteBaselineFromSent(connSlot, netIndex, objRec.SnapshotSlot, sentFieldMask);
                }
            }
        }

        ReclaimSentRecordTail(conn);
    }
    private void MarkPacketLost(int connSlot, ConnectionState conn, ref SentPacketRecord rec)
    {
        _ = connSlot;
        rec.Active = false;
        int storeCount = _stores.Length;
        int stride = System.Math.Max(1, storeCount);

        for (int r = 0; r < rec.RecordCount; r++)
        {
            SentObjectRecord objRec = conn.SentRecords[(int)((rec.RecordStart + r) & _sentRecordRingMask)];
            if (objRec.Sequence != rec.Sequence)
            {
                continue;
            }

            int netIndex = objRec.NetIndex;
            if (!_slotActive[netIndex] || _slotNetIds[netIndex].Generation != objRec.Generation)
            {
                continue;
            }

            int denseIdx = conn.Objects.FindDenseIndex(netIndex);
            if (denseIdx < 0)
            {
                continue;
            }

            if (conn.Objects.ObjectInFlightCount[denseIdx] > 0)
            {
                conn.Objects.ObjectInFlightCount[denseIdx]--;
            }

            if (objRec.Op == OpUpdate && conn.Objects.ObjectState[denseIdx] == ObjCreated)
            {
                int maskBase = denseIdx * stride;
                for (int s = 0; s < storeCount; s++)
                {
                    if ((objRec.ComponentMask & (1u << s)) != 0)
                    {
                        conn.Objects.PendingDirtyMask[maskBase + s] |=
                            conn.SentFieldMasks[(objRec.SnapshotSlot * stride) + s];
                    }
                }
            }
        }

        ReclaimSentRecordTail(conn);
    }
    private void ReclaimSentRecordTail(ConnectionState conn)
    {
        while (conn.OldestUnreclaimedPacketSeq < conn.NextPacketSeq)
        {
            int slot = (int)(conn.OldestUnreclaimedPacketSeq & _sentPacketRingMask);
            if (conn.SentPackets[slot].Active)
            {
                break;
            }
            conn.OldestUnreclaimedPacketSeq++;
        }

        if (conn.OldestUnreclaimedPacketSeq < conn.NextPacketSeq)
        {
            int oldestSlot = (int)(conn.OldestUnreclaimedPacketSeq & _sentPacketRingMask);
            conn.SentRecordTail = conn.SentPackets[oldestSlot].RecordStart;
        }
        else
        {
            conn.SentRecordTail = conn.SentRecordHead;
        }
    }
}
