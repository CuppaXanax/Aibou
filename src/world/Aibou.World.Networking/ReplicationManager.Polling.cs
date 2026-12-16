using Aibou.Networking;
using Aibou.World;
using Aibou.Core.Jobs;

namespace Aibou.World.Networking;

public sealed partial class ReplicationManager
{
    /// <summary>
    /// Executes one server-side poll using an internal monotonic tick.
    /// </summary>
    public void PollWorld(EntityWorld world)
    {
        PollWorld(world, new NetTick(++_internalPollTick));
    }
    /// <summary>
    /// Executes one server-side poll for <paramref name="tick"/>.
    /// </summary>
    public void PollWorld(EntityWorld world, NetTick tick)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (Role != ReplicationRole.Server)
        {
            return;
        }

        _lastServerTick = tick.Value;

        for (int i = _activeObjectCount - 1; i >= 0; i--)
        {
            int netIndex = _activeNetIndices[i];
            if (_slotPendingDestroy[netIndex])
            {
                if (_pendingDestroyRefCount[netIndex] <= 0)
                {
                    ReleaseNetSlot(netIndex);
                }
                continue;
            }

            EntityId entityId = _slotEntities[netIndex];
            if (!entityId.IsValid || !world.IsAlive(entityId))
            {
                StopReplicatingNetIndex(netIndex);
            }
        }

        int count = _activeObjectCount;
        if (count == 0)
        {
            return;
        }

        // Resolve all ECS ComponentTable<T> references on the main thread before dispatching worker threads.
        for (int s = 0; s < _stores.Length; s++)
        {
            _stores[s].PreparePoll(world);
        }

        _pollTickRef = tick;
        try
        {
            JobScheduler? jobs = JobScheduler;
            if (jobs is not null && count >= 512)
            {
                jobs.DispatchParallelFor(count, batchSize: 256, _parallelPollDelegate, adaptiveInlineThreshold: 512);
            }
            else
            {
                ExecuteParallelPollRange(0, count, 0);
            }
        }
        finally
        {
            for (int s = 0; s < _stores.Length; s++)
            {
                _stores[s].EndPoll();
            }
        }
    }
    /// <summary>
    /// Polls and flushes replication for one network tick.
    /// </summary>
    public void FlushTick(EntityWorld world, INetTransport transport, NetTick tick)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(transport);

        if (Role == ReplicationRole.Server)
        {
            PollWorld(world, tick);

            _alwaysRelevantCount = 0;
            _ownerOnlyCount = 0;
            if (InterestFilter is not null && (_alwaysRelevantPolicyCount > 0 || _ownerOnlyPolicyCount > 0))
            {
                for (int i = 0; i < _activeObjectCount; i++)
                {
                    int netIndex = _activeNetIndices[i];
                    if (_slotPendingDestroy[netIndex])
                    {
                        continue;
                    }

                    NetInterestPolicy policy = _interestPolicies[netIndex];
                    if (policy == NetInterestPolicy.AlwaysRelevant)
                    {
                        _alwaysRelevantBuffer[_alwaysRelevantCount++] = netIndex;
                    }
                    else if (policy == NetInterestPolicy.OwnerOnly && _entityOwners[netIndex].IsValid)
                    {
                        _ownerOnlyBuffer[_ownerOnlyCount++] = netIndex;
                    }
                }
            }

            int activeConns = 0;
            for (int c = 0; c < _connections.Length; c++)
            {
                if (_connections[c].Active)
                {
                    _activeConnectionSlots[activeConns++] = c;
                }
            }

            if (activeConns == 0)
            {
                return;
            }

            JobScheduler? jobs = JobScheduler;
            if (jobs is not null && activeConns >= 2)
            {
                _parallelWriteTick = tick;
                int batchSize = System.Math.Max(1, System.Math.Min(16, activeConns / System.Math.Max(1, jobs.TotalConcurrency * 2)));
                jobs.DispatchParallelFor(activeConns, batchSize: batchSize, _parallelWriteDelegate, adaptiveInlineThreshold: 2);

                for (int i = 0; i < activeConns; i++)
                {
                    ConnectionState conn = _connections[_activeConnectionSlots[i]];
                    for (int p = 0; p < conn.PreparedPacketCount; p++)
                    {
                        int len = conn.PreparedPacketLengths[p];
                        if (len > 0 && transport.TrySend(conn.ConnectionId, NetChannelKind.Unreliable, conn.PreparedBuffers[p].AsSpan(0, len)))
                        {
                            PacketsSent++;
                            TotalBytesSent += len;
                        }
                    }
                    conn.PreparedPacketCount = 0;
                }
            }
            else
            {
                for (int i = 0; i < activeConns; i++)
                {
                    int c = _activeConnectionSlots[i];
                    WriteServerPacketsForConnection(c, _connections[c], transport, tick, deferSend: false);
                }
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
    private void ExecuteParallelPollRange(int start, int end, int workerIndex)
    {
        _ = workerIndex;
        uint tickVal = _pollTickRef.Value;
        bool hasCustomFreq = _hasCustomPollFrequency;
        int storeCount = _stores.Length;

        for (int s = 0; s < storeCount; s++)
        {
            _stores[s].PollRange(
                _activeNetIndices,
                _slotEntities,
                _slotPendingDestroy,
                _pollFrequency,
                _lastPolledTick,
                _hasPolledOnce,
                hasCustomFreq,
                tickVal,
                start,
                end);
        }

        if (!hasCustomFreq)
        {
            return;
        }

        for (int i = start; i < end; i++)
        {
            int netIndex = _activeNetIndices[i];
            if (_slotPendingDestroy[netIndex])
            {
                continue;
            }

            int freq = _pollFrequency[netIndex];
            if (freq > 1 && _hasPolledOnce[netIndex] && unchecked(tickVal - _lastPolledTick[netIndex]) < (uint)freq)
            {
                continue;
            }

            _lastPolledTick[netIndex] = tickVal;
            _hasPolledOnce[netIndex] = true;
        }
    }
    private void ExecuteParallelWriteRange(int start, int end, int workerIndex)
    {
        _ = workerIndex;
        NetTick tick = _parallelWriteTick;
        for (int i = start; i < end; i++)
        {
            int c = _activeConnectionSlots[i];
            WriteServerPacketsForConnection(c, _connections[c], transport: null, tick, deferSend: true);
        }
    }
    private void WriteServerPacketsForConnection(
        int connSlot,
        ConnectionState conn,
        INetTransport? transport,
        NetTick tick,
        bool deferSend)
    {
        ExpireTimedOutPackets(connSlot, conn, tick);

        int storeCount = _stores.Length;
        int totalActiveObjects = _activeObjectCount;
        if (totalActiveObjects == 0 && conn.Objects.Count == 0)
        {
            return;
        }

        SpatialInterestFilter? filter = InterestFilter;
        NetPriorityAccumulator? prioritizer = PriorityAccumulator;

        int candidateCount;
        if (filter is not null)
        {
            uint markFrame = ++conn.RelevantMarkFrame;
            if (markFrame == 0)
            {
                markFrame = ++conn.RelevantMarkFrame;
            }

            int rawCount = filter.GatherRelevantObjects(
                connSlot,
                in conn.View,
                conn.ScratchRelevant.AsSpan(0, conn.Objects.Capacity),
                _alwaysRelevantBuffer.AsSpan(0, _alwaysRelevantCount));

            // B1: Enforce OwnerOnly and TeamMask policies on all gathered candidates.
            candidateCount = 0;
            for (int i = 0; i < rawCount; i++)
            {
                int netIndex = conn.ScratchRelevant[i];
                if (!_slotActive[netIndex] || _slotPendingDestroy[netIndex])
                {
                    continue;
                }

                NetInterestPolicy policy = _interestPolicies[netIndex];
                if (policy == NetInterestPolicy.OwnerOnly)
                {
                    if (!_entityOwners[netIndex].IsValid || _entityOwners[netIndex] != conn.ConnectionId)
                    {
                        continue;
                    }
                }
                else if (policy == NetInterestPolicy.TeamMask)
                {
                    if ((conn.View.TeamMask & _entityTeamMasks[netIndex]) == 0u)
                    {
                        continue;
                    }
                }

                conn.ScratchRelevant[candidateCount++] = netIndex;
            }

            // B1: Ensure OwnerOnly entities owned by this connection are included even outside spatial radius.
            for (int i = 0; i < _ownerOnlyCount && candidateCount < conn.ScratchRelevant.Length; i++)
            {
                int netIndex = _ownerOnlyBuffer[i];
                if (_entityOwners[netIndex] != conn.ConnectionId)
                {
                    continue;
                }

                bool alreadyPresent = false;
                for (int j = 0; j < candidateCount; j++)
                {
                    if (conn.ScratchRelevant[j] == netIndex)
                    {
                        alreadyPresent = true;
                        break;
                    }
                }

                if (!alreadyPresent)
                {
                    conn.ScratchRelevant[candidateCount++] = netIndex;
                }
            }

            // Pass 1: Stamp already-tracked relevant objects so Pass 2 preserves them and frees out-of-scope slots FIRST.
            for (int i = 0; i < candidateCount; i++)
            {
                int netIndex = conn.ScratchRelevant[i];
                int denseIdx = conn.Objects.FindDenseIndex(netIndex);
                if (denseIdx >= 0)
                {
                    conn.Objects.LastRelevantFrame[denseIdx] = markFrame;
                    byte existingState = conn.Objects.ObjectState[denseIdx];
                    if (existingState == ObjWaitOnDestroyAck)
                    {
                        if (conn.Objects.ObjectInFlightCount[denseIdx] == 0)
                        {
                            // Re-enter via OpCreate so a client that already processed a timed-out OpDestroy
                            // cleanly respawns the entity (and a client that still has it safely updates it).
                            conn.Objects.ObjectState[denseIdx] = ObjWaitOnCreateAck;
                            conn.Objects.StateEnteredTick[denseIdx] = tick.Value;
                            conn.Objects.SetAllComponentsDirty(denseIdx, _stores);
                        }
                    }
                    else
                    {
                        SyncObjectDirtyFromStoreVersions(conn, denseIdx, netIndex, storeCount, tick.Value);
                    }
                }
            }

            // Pass 2: Sweep out-of-scope tracked objects BEFORE inserting new ones, avoiding table thrashing under churn.
            int existingCandidateCount = candidateCount;
            for (int d = conn.Objects.Count - 1; d >= 0; d--)
            {
                int objNetIdx = conn.Objects.NetIndices[d];
                byte st = conn.Objects.ObjectState[d];

                if (conn.Objects.LastRelevantFrame[d] != markFrame)
                {
                    if (st == ObjWaitOnCreateAck)
                    {
                        if (conn.Objects.ObjectInFlightCount[d] == 0)
                        {
                            conn.Objects.RemoveAtDense(d);
                            prioritizer?.Remove(connSlot, objNetIdx);
                            continue;
                        }

                        conn.Objects.ObjectState[d] = ObjWaitOnDestroyAck;
                        conn.Objects.StateEnteredTick[d] = tick.Value;
                        st = ObjWaitOnDestroyAck;
                    }
                    else if (st == ObjCreated)
                    {
                        conn.Objects.ObjectState[d] = ObjWaitOnDestroyAck;
                        conn.Objects.StateEnteredTick[d] = tick.Value;
                        st = ObjWaitOnDestroyAck;
                    }
                }

                if (st == ObjWaitOnDestroyAck && conn.Objects.LastRelevantFrame[d] != markFrame && candidateCount < conn.ScratchRelevant.Length)
                {
                    conn.ScratchRelevant[candidateCount++] = objNetIdx;
                }
            }

            // Pass 3: Add newly relevant objects into freed sparse table slots.
            for (int i = 0; i < existingCandidateCount; i++)
            {
                int netIndex = conn.ScratchRelevant[i];
                if (conn.Objects.FindDenseIndex(netIndex) >= 0)
                {
                    continue;
                }

                if (conn.Objects.TryGetOrAdd(netIndex, markFrame, ObjWaitOnCreateAck, out int denseIdx, out _))
                {
                    conn.Objects.LastRelevantFrame[denseIdx] = markFrame;
                    conn.Objects.ObjectState[denseIdx] = ObjWaitOnCreateAck;
                    conn.Objects.ObjectInFlightCount[denseIdx] = 0;
                    conn.Objects.StateEnteredTick[denseIdx] = tick.Value;
                    conn.Objects.SetAllComponentsDirty(denseIdx, _stores);
                }
            }
        }
        else
        {
            candidateCount = conn.Objects.Count;
            for (int i = 0; i < candidateCount; i++)
            {
                int netIndex = conn.Objects.NetIndices[i];
                conn.ScratchRelevant[i] = netIndex;
                SyncObjectDirtyFromStoreVersions(conn, i, netIndex, storeCount, tick.Value);
            }
        }

        int effectiveBitBudget = conn.BitBudgetPerTick > 0
            ? System.Math.Min(conn.BitBudgetPerTick, PacketBufferPool.SafePayloadBudget * 8)
            : PacketBufferPool.SafePayloadBudget * 8;

        int writeListCount;
        int[] writeList;
        if (prioritizer is not null && candidateCount > 0)
        {
            float viewX = conn.View.ViewX;
            float viewZ = conn.View.ViewZ;
            float viewRadiusSq = conn.View.ViewRadius * conn.View.ViewRadius;
            int dirtyCount = 0;

            for (int i = 0; i < candidateCount; i++)
            {
                int netIndex = conn.ScratchRelevant[i];
                int denseIdx = conn.Objects.FindDenseIndex(netIndex);
                if (denseIdx < 0 || !NeedsObjectWrite(conn, denseIdx, storeCount))
                {
                    continue;
                }

                float distSq = 0f;
                if (filter is not null && filter.Grid.TryGetPosition(netIndex, out float ox, out float oz))
                {
                    float dx = ox - viewX;
                    float dz = oz - viewZ;
                    distSq = (dx * dx) + (dz * dz);
                }

                bool isDestroy = conn.Objects.ObjectState[denseIdx] == ObjWaitOnDestroyAck;
                bool isOwner = _entityOwners[netIndex].IsValid && _entityOwners[netIndex] == conn.ConnectionId;
                float basePrio = isDestroy ? 1000f : _entityBasePriorities[netIndex];
                prioritizer.Accumulate(connSlot, netIndex, basePrio, isDestroy ? 0f : distSq, viewRadiusSq, isOwner);
                conn.ScratchDirty[dirtyCount++] = netIndex;
            }

            int desiredK = System.Math.Min(dirtyCount, System.Math.Max(16, effectiveBitBudget / 48));
            writeListCount = prioritizer.SelectTopK(connSlot, conn.ScratchDirty.AsSpan(0, dirtyCount), conn.ScratchSelected, desiredK);
            writeList = conn.ScratchSelected;
        }
        else
        {
            writeListCount = candidateCount;
            writeList = conn.ScratchRelevant;
        }

        if (writeListCount == 0)
        {
            return;
        }

        int maxPackets = deferSend
            ? System.Math.Min(MaxPacketsPerTick, conn.PreparedBuffers.Length)
            : MaxPacketsPerTick;

        int packetsWritten = 0;
        int scannedTotal = 0;
        int cursor = prioritizer is not null ? 0 : (conn.ObjectCursor % writeListCount);
        conn.PreparedPacketCount = 0;

        while (packetsWritten < maxPackets && scannedTotal < writeListCount)
        {
            long nextPacketSeq = conn.NextPacketSeq;
            ushort seq = unchecked((ushort)nextPacketSeq);
            int sentPacketSlot = (int)(nextPacketSeq & _sentPacketRingMask);
            if (conn.SentPackets[sentPacketSlot].Active)
            {
                MarkPacketLost(connSlot, conn, ref conn.SentPackets[sentPacketSlot]);
                conn.ForcedRingLossCount++;
            }

            while ((conn.SentRecordHead - conn.SentRecordTail) > _sentRecordRingCapacity - MaxRecordsPerPacket &&
                   conn.OldestUnreclaimedPacketSeq < conn.NextPacketSeq)
            {
                int oldestSlot = (int)(conn.OldestUnreclaimedPacketSeq & _sentPacketRingMask);
                if (conn.SentPackets[oldestSlot].Active)
                {
                    MarkPacketLost(connSlot, conn, ref conn.SentPackets[oldestSlot]);
                    conn.ForcedRingLossCount++;
                }
                else
                {
                    ReclaimSentRecordTail(conn);
                }
            }

            byte[] packetBuf = deferSend ? conn.PreparedBuffers[packetsWritten] : conn.PreparedBuffers[0];
            var writer = new NetBitWriter(packetBuf);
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

            while (scannedTotal < writeListCount)
            {
                if ((recordStart + recordCount - conn.SentRecordTail) >= _sentRecordRingCapacity)
                {
                    break;
                }

                if (cursor >= writeListCount)
                {
                    cursor = 0;
                }

                int netIndex = writeList[cursor];
                int denseIdx = conn.Objects.FindDenseIndex(netIndex);
                if (denseIdx < 0)
                {
                    cursor++;
                    scannedTotal++;
                    continue;
                }

                byte objState = conn.Objects.ObjectState[denseIdx];
                if (objState == ObjInvalid)
                {
                    cursor++;
                    scannedTotal++;
                    continue;
                }

                bool needsWrite = false;
                byte op = OpEnd;
                ulong compMaskToSend = 0;
                int maskBase = denseIdx * System.Math.Max(1, storeCount);

                if (objState == ObjWaitOnCreateAck)
                {
                    if (conn.Objects.ObjectInFlightCount[denseIdx] == 0)
                    {
                        needsWrite = true;
                        op = OpCreate;
                        compMaskToSend = storeCount == 0 ? 0UL : (storeCount == 64 ? ulong.MaxValue : (1UL << storeCount) - 1UL);
                    }
                }
                else if (objState == ObjWaitOnDestroyAck)
                {
                    if (conn.Objects.ObjectInFlightCount[denseIdx] == 0)
                    {
                        needsWrite = true;
                        op = OpDestroy;
                    }
                }
                else if (objState == ObjCreated)
                {
                    for (int s = 0; s < storeCount; s++)
                    {
                        if (conn.Objects.PendingDirtyMask[maskBase + s] != 0UL)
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
                    cursor++;
                    scannedTotal++;
                    continue;
                }

                NetBitWriterMark mark = writer.Mark();
                int snapshotSlot = (int)((recordStart + recordCount) & _sentRecordRingMask);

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
                            : conn.Objects.PendingDirtyMask[maskBase + s];
                        ulong sentFieldMask = _stores[s].WriteComponent(
                            ref writer,
                            connSlot,
                            netIndex,
                            op == OpCreate,
                            changeMask,
                            snapshotSlot);
                        conn.SentFieldMasks[(snapshotSlot * System.Math.Max(1, storeCount)) + s] = sentFieldMask;
                    }
                }

                if (writer.Overflowed || writer.BitPosition + 2 > effectiveBitBudget || writer.RemainingBits < 2)
                {
                    writer.Rewind(mark);
                    if (maxObjectsInPacket == 0)
                    {
                        cursor++;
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
                conn.Objects.ObjectInFlightCount[denseIdx]++;

                if (op is OpUpdate or OpCreate)
                {
                    for (int s = 0; s < storeCount; s++)
                    {
                        if ((compMaskToSend & (1UL << s)) != 0)
                        {
                            conn.Objects.PendingDirtyMask[maskBase + s] = 0UL;
                        }
                    }

                    conn.Objects.DirtySinceTick[denseIdx] = 0;
                }

                prioritizer?.ResetPriority(connSlot, netIndex);

                cursor++;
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

            if (deferSend)
            {
                conn.PreparedPacketLengths[packetsWritten] = byteLength;
                conn.PreparedPacketCount = packetsWritten + 1;
            }
            else if (transport is not null &&
                     transport.TrySend(conn.ConnectionId, NetChannelKind.Unreliable, packetBuf.AsSpan(0, byteLength)))
            {
                PacketsSent++;
                TotalBytesSent += byteLength;
            }

            packetsWritten++;
            if (conn.BitBudgetPerTick > 0)
            {
                break;
            }
        }

        if (scannedTotal < writeListCount)
        {
            uint threshold = (uint)_starvationThresholdTicks;
            int remCursor = cursor;
            for (int rem = scannedTotal; rem < writeListCount; rem++)
            {
                if (remCursor >= writeListCount)
                {
                    remCursor = 0;
                }

                int skippedNetIndex = writeList[remCursor++];
                int skippedDense = conn.Objects.FindDenseIndex(skippedNetIndex);
                if (skippedDense >= 0)
                {
                    uint dirtySince = conn.Objects.DirtySinceTick[skippedDense];
                    if (dirtySince != 0u && unchecked(tick.Value - dirtySince) > threshold)
                    {
                        conn.StarvedObjectEvents++;
                        conn.Objects.DirtySinceTick[skippedDense] = tick.Value;
                    }
                }
            }
        }

        if (prioritizer is null)
        {
            conn.ObjectCursor = cursor;
        }
    }
}
