using Aibou.Networking;
using Aibou.World;

namespace Aibou.World.Networking;

public sealed partial class ReplicationManager
{
    /// <summary>
    /// Polls transport events and queues their processing at the world's next command-commit boundary.
    /// Call <see cref="EntityWorld.CommitCommands"/> explicitly when processing is required before the next
    /// <see cref="EntityWorld.BeginFrame(float)"/>. Queued packet buffers remain owned until commit or world reset.
    /// </summary>
    /// <param name="transport">The transport to poll.</param>
    /// <param name="world">The world whose commit boundary applies replication changes.</param>
    /// <returns>The number of transport events staged for commit.</returns>
    public int QueueTransportEventsForCommit(INetTransport transport, EntityWorld world)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(world);

        int queued = 0;
        lock (_pendingCommitGate)
        {
            if ((_pendingCommitCount > 0 || _pendingCommitScheduled) && _pendingCommitWorld != world)
            {
                throw new InvalidOperationException("Pending replication events are already bound to another world.");
            }

            while (_pendingCommitCount < _pendingCommitEvents.Length &&
                   transport.TryPollEvent(out NetTransportEvent transportEvent))
            {
                int tail = (_pendingCommitHead + _pendingCommitCount) % _pendingCommitEvents.Length;
                _pendingCommitEvents[tail] = transportEvent;
                _pendingCommitCount++;
                queued++;
            }

            if (_pendingCommitCount > 0 && !_pendingCommitScheduled)
            {
                _pendingCommitScheduled = true;
                _pendingCommitWorld = world;
                try
                {
                    world.EnqueueCommand(_commitPendingTransportEvents, _discardPendingTransportEvents);
                }
                catch
                {
                    _pendingCommitScheduled = false;
                    _pendingCommitWorld = null;
                    throw;
                }
            }
        }

        return queued;
    }

    private void CommitPendingTransportEvents(EntityWorld world)
    {
        while (true)
        {
            NetTransportEvent transportEvent;
            lock (_pendingCommitGate)
            {
                if (_pendingCommitCount == 0)
                {
                    _pendingCommitScheduled = false;
                    _pendingCommitWorld = null;
                    return;
                }

                transportEvent = _pendingCommitEvents[_pendingCommitHead];
                _pendingCommitEvents[_pendingCommitHead] = default;
                _pendingCommitHead = (_pendingCommitHead + 1) % _pendingCommitEvents.Length;
                _pendingCommitCount--;
            }

            ProcessTransportEvent(transportEvent, world);
        }
    }

    private void DiscardPendingTransportEvents()
    {
        lock (_pendingCommitGate)
        {
            for (int i = 0; i < _pendingCommitCount; i++)
            {
                int slot = (_pendingCommitHead + i) % _pendingCommitEvents.Length;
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
