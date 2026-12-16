using Aibou.Core.Jobs;
using Aibou.Networking;
using Aibou.World;

namespace Aibou.World.Networking;

public sealed partial class ReplicationManager
{
    private void OnConnected(NetConnectionId connectionId)
    {
        if (!connectionId.IsValid)
        {
            return;
        }

        int slot = FindConnectionSlot(connectionId);
        if (slot >= 0)
        {
            return;
        }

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

        if (slot < 0)
        {
            return;
        }

        ConnectionState conn = _connections[slot];
        conn.Reset(connectionId);

        for (int s = 0; s < _stores.Length; s++)
        {
            _stores[s].ClearConnection(slot);
        }

        InterestFilter?.ClearConnection(slot);
        PriorityAccumulator?.ClearConnection(slot);

        if (Role == ReplicationRole.Server && InterestFilter is null)
        {
            int limit = System.Math.Min(_activeObjectCount, conn.Objects.Capacity);
            for (int i = 0; i < limit; i++)
            {
                int netIndex = _activeNetIndices[i];
                if (_slotPendingDestroy[netIndex])
                {
                    continue;
                }

                if (conn.Objects.TryGetOrAdd(netIndex, conn.RelevantMarkFrame, ObjWaitOnCreateAck, out int denseIdx, out _))
                {
                    conn.Objects.ObjectState[denseIdx] = ObjWaitOnCreateAck;
                    conn.Objects.ObjectInFlightCount[denseIdx] = 0;
                    conn.Objects.StateEnteredTick[denseIdx] = _lastServerTick;
                    conn.Objects.SetAllComponentsDirty(denseIdx, _stores);
                }
            }
        }
    }
    private void OnDisconnected(NetConnectionId connectionId)
    {
        int slot = FindConnectionSlot(connectionId);
        if (slot < 0)
        {
            return;
        }

        ConnectionState conn = _connections[slot];
        if (Role == ReplicationRole.Server)
        {
            for (int d = 0; d < conn.Objects.Count; d++)
            {
                int netIndex = conn.Objects.NetIndices[d];
                if (_slotPendingDestroy[netIndex] && conn.Objects.ObjectState[d] == ObjWaitOnDestroyAck)
                {
                    if (--_pendingDestroyRefCount[netIndex] <= 0)
                    {
                        _pendingDestroyRefCount[netIndex] = 0;
                        ReleaseNetSlot(netIndex);
                    }
                }
            }
        }

        conn.Clear();
        for (int s = 0; s < _stores.Length; s++)
        {
            _stores[s].ClearConnection(slot);
        }

        InterestFilter?.ClearConnection(slot);
        PriorityAccumulator?.ClearConnection(slot);
    }
}
