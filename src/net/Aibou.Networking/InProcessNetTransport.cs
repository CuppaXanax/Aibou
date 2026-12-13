using Aibou.Core.Memory;

namespace Aibou.Networking;

/// <summary>
/// Provides a zero-copy-handoff, lock-free <see cref="SpscRing{T}"/> in-process transport linking a server endpoint and one or more client endpoints, with optional deterministic <see cref="NetConditioner"/> impairment simulation.
/// </summary>
public sealed class InProcessNetTransport : INetTransport
{
    private readonly PacketBufferPool _pool;
    private readonly bool _ownsPool;
    private readonly SpscRing<NetTransportEvent> _incomingRing;
    private readonly NetConditioner? _inboundConditioner;
    private readonly InProcessNetTransport?[] _peers;
    private readonly NetConnectionId[] _remoteConnectionIds;
    private uint _nextPeerId = 1;
    private bool _disposed;

    private InProcessNetTransport(
        bool isServer,
        PacketBufferPool pool,
        bool ownsPool,
        int ringCapacity,
        NetConditionerOptions? inboundConditionerOptions,
        int maxPeers)
    {
        IsServer = isServer;
        _pool = pool;
        _ownsPool = ownsPool;
        _incomingRing = new SpscRing<NetTransportEvent>(ringCapacity);
        if (inboundConditionerOptions is not null && inboundConditionerOptions.IsActive)
        {
            _inboundConditioner = new NetConditioner(inboundConditionerOptions, ringCapacity);
        }

        _peers = new InProcessNetTransport?[maxPeers + 1];
        _remoteConnectionIds = new NetConnectionId[maxPeers + 1];
    }

    /// <inheritdoc />
    public bool IsServer { get; }

    /// <inheritdoc />
    public PacketBufferPool BufferPool => _pool;

    /// <summary>
    /// Gets the inbound <see cref="NetConditioner"/> attached to this endpoint, if impairment simulation is enabled.
    /// </summary>
    public NetConditioner? InboundConditioner => _inboundConditioner;

    /// <summary>
    /// Creates a connected in-process server and client transport pair sharing a single <see cref="PacketBufferPool"/>.
    /// </summary>
    /// <param name="serverToClientOptions">Optional impairment options applied to packets traveling from server to client.</param>
    /// <param name="clientToServerOptions">Optional impairment options applied to packets traveling from client to server.</param>
    /// <param name="ringCapacity">The power-of-two capacity of each directional <see cref="SpscRing{T}"/>.</param>
    /// <param name="poolCapacity">The number of preallocated MTU packet buffers in the shared <see cref="PacketBufferPool"/>.</param>
    /// <param name="maxClients">The maximum number of clients that may attach to the server endpoint.</param>
    /// <returns>A tuple containing the connected <c>Server</c> and <c>Client</c> transport instances.</returns>
    public static (InProcessNetTransport Server, InProcessNetTransport Client) CreatePair(
        NetConditionerOptions? serverToClientOptions = null,
        NetConditionerOptions? clientToServerOptions = null,
        int ringCapacity = 2048,
        int poolCapacity = 4096,
        int maxClients = 16)
    {
        var pool = new PacketBufferPool(poolCapacity);
        var server = new InProcessNetTransport(
            isServer: true,
            pool: pool,
            ownsPool: true,
            ringCapacity: ringCapacity,
            inboundConditionerOptions: clientToServerOptions,
            maxPeers: maxClients);

        InProcessNetTransport client = server.AttachClient(serverToClientOptions, ringCapacity);
        return (server, client);
    }

    /// <summary>
    /// Attaches a new client endpoint to this server transport and enqueues <see cref="NetTransportEventKind.Connected"/> events on both sides.
    /// </summary>
    /// <param name="serverToClientOptions">Optional impairment options applied to packets delivered to the new client.</param>
    /// <param name="ringCapacity">The power-of-two capacity of the client's receive ring.</param>
    /// <returns>The connected client <see cref="InProcessNetTransport"/>.</returns>
    /// <exception cref="InvalidOperationException">Called on a client transport or maximum peer capacity has been reached.</exception>
    public InProcessNetTransport AttachClient(NetConditionerOptions? serverToClientOptions = null, int ringCapacity = 2048)
    {
        if (!IsServer)
        {
            throw new InvalidOperationException("Only a server InProcessNetTransport can attach clients.");
        }

        if (_nextPeerId >= (uint)_peers.Length)
        {
            throw new InvalidOperationException("Maximum client peer capacity reached for InProcessNetTransport.");
        }

        uint serverSideId = _nextPeerId++;
        var serverConnId = new NetConnectionId(serverSideId);
        var clientConnId = new NetConnectionId(1u);

        var client = new InProcessNetTransport(
            isServer: false,
            pool: _pool,
            ownsPool: false,
            ringCapacity: ringCapacity,
            inboundConditionerOptions: serverToClientOptions,
            maxPeers: 1);

        _peers[serverSideId] = client;
        _remoteConnectionIds[serverSideId] = clientConnId;

        client._peers[1] = this;
        client._remoteConnectionIds[1] = serverConnId;

        _incomingRing.TryEnqueue(new NetTransportEvent(NetTransportEventKind.Connected, serverConnId, NetChannelKind.Control));
        client._incomingRing.TryEnqueue(new NetTransportEvent(NetTransportEventKind.Connected, clientConnId, NetChannelKind.Control));
        return client;
    }

    /// <summary>
    /// Advances this endpoint's inbound <see cref="NetConditioner"/> by <paramref name="deltaTimeSeconds"/> and moves any ready packets into the receive ring.
    /// </summary>
    /// <param name="deltaTimeSeconds">The elapsed simulation time in seconds.</param>
    public void AdvanceConditioner(double deltaTimeSeconds)
    {
        if (_inboundConditioner is null || _disposed)
        {
            return;
        }

        _inboundConditioner.Advance(deltaTimeSeconds);
        while (_inboundConditioner.TryDequeueReady(out NetTransportEvent ready))
        {
            if (!_incomingRing.TryEnqueue(ready))
            {
                ready.Packet.Release();
            }
        }
    }

    /// <inheritdoc />
    public bool TryPollEvent(out NetTransportEvent transportEvent)
    {
        if (_disposed)
        {
            transportEvent = default;
            return false;
        }

        return _incomingRing.TryDequeue(out transportEvent);
    }

    /// <inheritdoc />
    public bool TrySend(NetConnectionId connectionId, NetChannelKind channel, ReadOnlySpan<byte> payload)
    {
        if (_disposed || !connectionId.IsValid || connectionId.Value >= (uint)_peers.Length)
        {
            return false;
        }

        InProcessNetTransport? peer = _peers[connectionId.Value];
        if (peer is null || peer._disposed)
        {
            return false;
        }

        if (payload.Length > _pool.BufferSize)
        {
            return false;
        }

        if (!_pool.TryRent(out PacketBuffer buffer))
        {
            return false;
        }

        payload.CopyTo(buffer.BufferSpan);
        buffer = buffer.WithLength(payload.Length);
        NetConnectionId remoteConnId = _remoteConnectionIds[connectionId.Value];

        if (peer._inboundConditioner is not null)
        {
            return peer._inboundConditioner.Enqueue(remoteConnId, channel, buffer);
        }

        if (!peer._incomingRing.TryEnqueue(new NetTransportEvent(NetTransportEventKind.Data, remoteConnId, channel, buffer)))
        {
            buffer.Release();
            return false;
        }

        return true;
    }

    /// <inheritdoc />
    public void Disconnect(NetConnectionId connectionId)
    {
        if (!connectionId.IsValid || connectionId.Value >= (uint)_peers.Length)
        {
            return;
        }

        InProcessNetTransport? peer = _peers[connectionId.Value];
        if (peer is null)
        {
            return;
        }

        NetConnectionId remoteConnId = _remoteConnectionIds[connectionId.Value];
        _peers[connectionId.Value] = null;
        _remoteConnectionIds[connectionId.Value] = NetConnectionId.Invalid;

        if (remoteConnId.IsValid && remoteConnId.Value < (uint)peer._peers.Length)
        {
            peer._peers[remoteConnId.Value] = null;
            peer._remoteConnectionIds[remoteConnId.Value] = NetConnectionId.Invalid;
            peer._incomingRing.TryEnqueue(new NetTransportEvent(NetTransportEventKind.Disconnected, remoteConnId, NetChannelKind.Control));
        }

        _incomingRing.TryEnqueue(new NetTransportEvent(NetTransportEventKind.Disconnected, connectionId, NetChannelKind.Control));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _inboundConditioner?.Dispose();

        while (_incomingRing.TryDequeue(out NetTransportEvent ev))
        {
            if (ev.Kind == NetTransportEventKind.Data)
            {
                ev.Packet.Release();
            }
        }

        Array.Clear(_peers, 0, _peers.Length);

        if (_ownsPool)
        {
            _pool.Dispose();
        }
    }
}
