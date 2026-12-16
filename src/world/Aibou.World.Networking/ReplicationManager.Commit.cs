using Aibou.Networking;
using Aibou.World;

namespace Aibou.World.Networking;

public sealed partial class ReplicationManager
{
    /// <summary>
    /// Polls at most <see cref="MaxEventsPerCommit"/> transport events and queues their processing at the world's
    /// next command-commit boundary. Calls made while a batch is queued do not poll; invoke again after commit
    /// to process the next batch.
    /// Call <see cref="EntityWorld.CommitCommands"/> explicitly when processing is required before the next
    /// <see cref="EntityWorld.BeginFrame(float)"/>. Queued packet buffers remain owned until commit or world reset.
    /// </summary>
    /// <param name="transport">The transport to poll.</param>
    /// <param name="world">The world whose commit boundary applies replication changes.</param>
    /// <returns>The number of transport events staged for commit; zero when a batch is already queued.</returns>
    public int QueueTransportEventsForCommit(INetTransport transport, EntityWorld world)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(world);

        int queued = 0;
        lock (_pendingCommitGate)
        {
            if (_pendingCommitScheduled)
            {
                return 0;
            }

            if (_pendingCommitCount > 0 && _pendingCommitWorld != world)
            {
                throw new InvalidOperationException("Pending replication events are already bound to another world.");
            }

            _pendingCommitEvents ??= new NetTransportEvent[_pendingCommitCapacity];
            try
            {
                while (_pendingCommitCount < _pendingCommitCapacity && queued < _maxEventsPerCommit)
                {
                    if (!transport.TryPollEvent(out NetTransportEvent transportEvent))
                    {
                        break;
                    }

                    int tail = (_pendingCommitHead + _pendingCommitCount) % _pendingCommitCapacity;
                    _pendingCommitEvents[tail] = transportEvent;
                    _pendingCommitCount++;
                    queued++;
                }
            }
            catch
            {
                QueuePendingCommitOrDiscard(world);
                throw;
            }

            QueuePendingCommitOrDiscard(world);
        }
        return queued;
    }

    private void CommitPendingTransportEvents(EntityWorld world)
    {
        int batchCount;
        lock (_pendingCommitGate)
        {
            batchCount = _pendingCommitCount;
        }

        try
        {
            for (int i = 0; i < batchCount; i++)
            {
                NetTransportEvent transportEvent;
                lock (_pendingCommitGate)
                {
                    if (_pendingCommitCount == 0)
                    {
                        break;
                    }

                    transportEvent = _pendingCommitEvents![_pendingCommitHead];
                    _pendingCommitEvents[_pendingCommitHead] = default;
                    _pendingCommitHead = (_pendingCommitHead + 1) % _pendingCommitCapacity;
                    _pendingCommitCount--;
                }

                ProcessTransportEvent(transportEvent, world);
            }
        }
        catch
        {
            DiscardPendingTransportEvents();
            throw;
        }

        // Failure already released the batch. A producer may have scheduled its successor.
        lock (_pendingCommitGate)
        {
            _pendingCommitScheduled = false;
            _pendingCommitWorld = null;
        }
    }

    private void QueuePendingCommitOrDiscard(EntityWorld world)
    {
        lock (_pendingCommitGate)
        {
            if (_pendingCommitCount == 0 || _pendingCommitScheduled)
            {
                return;
            }

            _pendingCommitScheduled = true;
            _pendingCommitWorld = world;
            try
            {
                world.EnqueueCommand(_commitPendingTransportEvents, _discardPendingTransportEvents);
            }
            catch
            {
                DiscardPendingTransportEvents();
                throw;
            }
        }
    }

    private void DiscardPendingTransportEvents()
    {
        lock (_pendingCommitGate)
        {
            if (_pendingCommitEvents is null)
            {
                return;
            }

            for (int i = 0; i < _pendingCommitCount; i++)
            {
                int slot = (_pendingCommitHead + i) % _pendingCommitCapacity;
                NetTransportEvent transportEvent = _pendingCommitEvents[slot];
                if (transportEvent.Kind == NetTransportEventKind.Data)
                {
                    transportEvent.Packet.Release();
                }

                _pendingCommitEvents[slot] = default;
            }

            _pendingCommitHead = 0;
            _pendingCommitCount = 0;
            _pendingCommitScheduled = false;
            _pendingCommitWorld = null;
        }
    }

    private void ProcessTransportEvent(NetTransportEvent transportEvent, EntityWorld world)
    {
        switch (transportEvent.Kind)
        {
            case NetTransportEventKind.Connected:
                OnConnected(transportEvent.ConnectionId);
                break;
            case NetTransportEventKind.Disconnected:
                OnDisconnected(transportEvent.ConnectionId);
                break;
            case NetTransportEventKind.Data:
                try
                {
                    ProcessIncomingPacket(transportEvent.ConnectionId, transportEvent.Packet.Payload, world);
                }
                finally
                {
                    transportEvent.Packet.Release();
                }
                break;
        }
    }
}
