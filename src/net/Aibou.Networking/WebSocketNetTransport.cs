using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using Aibou.Core.Memory;

namespace Aibou.Networking;

/// <summary>
/// WebSocket implementation of <see cref="INetTransport"/> supporting both server (<see cref="HttpListener"/> WebSocket accept loop on desktop/cloud) and client (<see cref="ClientWebSocket"/> on desktop and browser WASM), draining binary frames through lock-free per-peer <see cref="SpscRing{T}"/> queues with zero steady-state allocations on the simulation thread.
/// </summary>
public sealed class WebSocketNetTransport : INetTransport
{
    private const int FrameHeaderSize = 1; // [channel:1]

    private readonly PacketBufferPool _pool;
    private readonly bool _ownsPool;
    private readonly CancellationTokenSource _cts = new();
    private readonly PeerState[] _peers;
    private readonly HttpListener? _listener;
    private readonly object _slotGate = new();
    private int _pollCursor;
    private volatile bool _disposed;
    private Task _connectionLoop = Task.CompletedTask;

    private sealed class PeerState : IDisposable
    {
        public readonly NetConnectionId ConnectionId;
        public readonly SpscRing<NetTransportEvent> ReceiveRing;
        public readonly SpscRing<PacketBuffer> SendRing;
        public readonly SemaphoreSlim SendSignal;
        public readonly byte[] RecvScratch;
        public readonly byte[] SendScratch;

        public volatile int InUse;
        public volatile int Active;
        public WebSocket? Socket;
        public CancellationTokenSource? PeerCts;
        public Task? ReceiveTask;
        public Task? SendTask;

        public PeerState(NetConnectionId connectionId, int bufferSize, int ringCapacity)
        {
            ConnectionId = connectionId;
            ReceiveRing = new SpscRing<NetTransportEvent>(ringCapacity);
            SendRing = new SpscRing<PacketBuffer>(ringCapacity);
            SendSignal = new SemaphoreSlim(0, int.MaxValue);
            RecvScratch = new byte[bufferSize + FrameHeaderSize];
            SendScratch = new byte[bufferSize + FrameHeaderSize];
        }

        public void DrainSendQueue()
        {
            while (SendRing.TryDequeue(out PacketBuffer buf))
            {
                buf.Release();
            }

            try
            {
                while (SendSignal.Wait(0))
                {
                }
            }
            catch (ObjectDisposedException)
            {
                // Concurrent shutdown may dispose this peer resource before its idempotent cleanup runs.
            }
        }

        public void Dispose()
        {
            Active = 0;
            try
            {
                PeerCts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Concurrent shutdown may dispose this peer resource before its idempotent cleanup runs.
            }

            try
            {
                Socket?.Abort();
            }
            catch (ObjectDisposedException)
            {
                // Concurrent shutdown may dispose this peer resource before its idempotent cleanup runs.
            }

            Task? recv = ReceiveTask;
            Task? send = SendTask;
            try
            {
                if (recv is not null && !recv.IsCompleted)
                {
                    recv.Wait(TimeSpan.FromSeconds(2));
                }

                if (send is not null && !send.IsCompleted)
                {
                    send.Wait(TimeSpan.FromSeconds(2));
                }
            }
            catch (AggregateException)
            {
                // Peer task faults are represented by disconnection; disposal waits are best effort.
            }

            try
            {
                Socket?.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // Concurrent shutdown may dispose this peer resource before its idempotent cleanup runs.
            }

            try
            {
                PeerCts?.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // Concurrent shutdown may dispose this peer resource before its idempotent cleanup runs.
            }

            PeerCts = null;
            Socket = null;
            ReceiveTask = null;
            SendTask = null;
            InUse = 0;

            while (ReceiveRing.TryDequeue(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Data)
                {
                    ev.Packet.Release();
                }
            }

            DrainSendQueue();
            SendSignal.Dispose();
        }
    }

    private WebSocketNetTransport(
        bool isServer,
        HttpListener? listener,
        int localPort,
        int maxConnections,
        PacketBufferPool? bufferPool,
        int ringCapacity)
    {
        IsServer = isServer;
        _listener = listener;
        LocalPort = localPort;
        _pool = bufferPool ?? new PacketBufferPool(capacity: 2048);
        _ownsPool = bufferPool is null;
        _peers = new PeerState[maxConnections + 1];

        for (int i = 1; i <= maxConnections; i++)
        {
            _peers[i] = new PeerState(new NetConnectionId((uint)i), _pool.BufferSize, ringCapacity);
        }
    }

    /// <inheritdoc />
    public bool IsServer { get; }

    /// <inheritdoc />
    public PacketBufferPool BufferPool => _pool;

    /// <summary>
    /// Gets the local TCP port bound by a server transport, or <c>0</c> for client transports or custom prefixes without a numeric port.
    /// </summary>
    public int LocalPort { get; }

    /// <summary>
    /// Gets a value indicating whether a client transport is currently connected to its remote WebSocket server.
    /// </summary>
    public bool IsConnected => !IsServer && _peers.Length > 1 && _peers[1].Active != 0;

    /// <summary>
    /// Gets the number of currently connected peers.
    /// </summary>
    public int ActivePeerCount
    {
        get
        {
            int count = 0;
            for (int i = 1; i < _peers.Length; i++)
            {
                if (_peers[i].Active != 0)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>
    /// Creates a WebSocket server transport bound to <c>http://127.0.0.1:{port}/</c>.
    /// Pass <paramref name="port"/> = <c>0</c> to select an available ephemeral loopback port automatically.
    /// </summary>
    public static WebSocketNetTransport CreateServer(
        int port = 0,
        int maxConnections = 64,
        PacketBufferPool? bufferPool = null,
        int ringCapacity = 512)
    {
        if (OperatingSystem.IsBrowser())
        {
            throw new PlatformNotSupportedException("WebSocketNetTransport server mode is not supported on browser-wasm.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxConnections);

        if (port > 0)
        {
            string prefix = $"http://127.0.0.1:{port}/";
            return CreateServerCore(prefix, port, maxConnections, bufferPool, ringCapacity);
        }

        for (int attempt = 0; attempt < 8; attempt++)
        {
            int candidatePort = FindFreeLoopbackPort();
            string prefix = $"http://127.0.0.1:{candidatePort}/";
            try
            {
                return CreateServerCore(prefix, candidatePort, maxConnections, bufferPool, ringCapacity);
            }
            catch (HttpListenerException) when (attempt < 7)
            {
                // An ephemeral port may have been claimed after probing; retry with another candidate.
            }
        }

        throw new InvalidOperationException("Failed to bind WebSocketNetTransport server to an ephemeral loopback port.");
    }

    /// <summary>
    /// Creates a WebSocket server transport bound to the specified HTTP listener prefix (for example, <c>http://127.0.0.1:8080/ws/</c>).
    /// </summary>
    public static WebSocketNetTransport CreateServer(
        string httpPrefix,
        int maxConnections = 64,
        PacketBufferPool? bufferPool = null,
        int ringCapacity = 512)
    {
        if (OperatingSystem.IsBrowser())
        {
            throw new PlatformNotSupportedException("WebSocketNetTransport server mode is not supported on browser-wasm.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(httpPrefix);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxConnections);

        int parsedPort = Uri.TryCreate(httpPrefix, UriKind.Absolute, out Uri? uri) ? uri.Port : 0;
        return CreateServerCore(httpPrefix, parsedPort, maxConnections, bufferPool, ringCapacity);
    }

    /// <summary>
    /// Creates a WebSocket client transport targeting <paramref name="serverUri"/> and begins connecting asynchronously.
    /// Works on both desktop runtimes and browser WASM.
    /// </summary>
    public static WebSocketNetTransport CreateClient(
        Uri serverUri,
        PacketBufferPool? bufferPool = null,
        int ringCapacity = 512)
    {
        ArgumentNullException.ThrowIfNull(serverUri);

        var transport = new WebSocketNetTransport(
            isServer: false,
            listener: null,
            localPort: 0,
            maxConnections: 1,
            bufferPool: bufferPool,
            ringCapacity: ringCapacity);

        transport._connectionLoop = transport.RunClientConnectLoopAsync(serverUri);
        return transport;
    }

    /// <inheritdoc />
    public bool TryPollEvent(out NetTransportEvent transportEvent)
    {
        if (_disposed)
        {
            transportEvent = default;
            return false;
        }

        if (_connectionLoop.IsFaulted)
        {
            _connectionLoop.GetAwaiter().GetResult();
        }

        int peerCount = _peers.Length - 1;
        if (peerCount <= 0)
        {
            transportEvent = default;
            return false;
        }

        int start = _pollCursor;
        for (int offset = 0; offset < peerCount; offset++)
        {
            int idx = ((start + offset) % peerCount) + 1;
            if (_peers[idx].ReceiveRing.TryDequeue(out transportEvent))
            {
                _pollCursor = idx % peerCount;
                return true;
            }
        }

        transportEvent = default;
        return false;
    }

    /// <inheritdoc />
    public bool TrySend(NetConnectionId connectionId, NetChannelKind channel, ReadOnlySpan<byte> payload)
    {
        if (_disposed || !connectionId.IsValid || connectionId.Value >= (uint)_peers.Length)
        {
            return false;
        }

        PeerState peer = _peers[connectionId.Value];
        if (peer.Active == 0)
        {
            return false;
        }

        if (payload.Length + FrameHeaderSize > _pool.BufferSize)
        {
            return false;
        }

        if (!_pool.TryRent(out PacketBuffer buffer))
        {
            return false;
        }

        Span<byte> dest = buffer.BufferSpan;
        dest[0] = (byte)channel;
        payload.CopyTo(dest.Slice(FrameHeaderSize));
        buffer = buffer.WithLength(payload.Length + FrameHeaderSize);

        if (!peer.SendRing.TryEnqueue(in buffer))
        {
            buffer.Release();
            return false;
        }

        try
        {
            peer.SendSignal.Release();
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public void Disconnect(NetConnectionId connectionId)
    {
        if (_disposed || !connectionId.IsValid || connectionId.Value >= (uint)_peers.Length)
        {
            return;
        }

        PeerState peer = _peers[connectionId.Value];
        if (Interlocked.Exchange(ref peer.Active, 0) == 0)
        {
            return;
        }

        // B6: Never enqueue directly to peer.ReceiveRing here — RunPeerReceiveLoopAsync is the sole
        // producer for ReceiveRing so SPSC invariants are strictly preserved. Cancelling PeerCts and
        // aborting the socket wakes RunPeerReceiveLoopAsync, whose finally block emits Disconnected.
        try
        {
            peer.PeerCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Concurrent shutdown may dispose this peer resource before its idempotent cleanup runs.
        }

        WebSocket? ws = peer.Socket;
        if (ws is not null)
        {
            try
            {
                ws.Abort();
            }
            catch (ObjectDisposedException)
            {
                // Concurrent shutdown may dispose this peer resource before its idempotent cleanup runs.
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Concurrent shutdown may dispose this peer resource before its idempotent cleanup runs.
        }

        if (_listener is not null)
        {
            try
            {
                _listener.Stop();
                _listener.Close();
            }
            catch (ObjectDisposedException)
            {
                // Concurrent shutdown may dispose this peer resource before its idempotent cleanup runs.
            }
            catch (HttpListenerException)
            {
                // The listener may be stopped concurrently; remaining peer cleanup must still proceed.
            }
        }

        for (int i = 1; i < _peers.Length; i++)
        {
            _peers[i].Dispose();
        }

        _cts.Dispose();

        if (_ownsPool)
        {
            _pool.Dispose();
        }
    }

    private static WebSocketNetTransport CreateServerCore(
        string httpPrefix,
        int localPort,
        int maxConnections,
        PacketBufferPool? bufferPool,
        int ringCapacity)
    {
        if (OperatingSystem.IsBrowser())
        {
            throw new PlatformNotSupportedException("WebSocketNetTransport server mode is not supported on browser-wasm.");
        }

        var listener = new HttpListener();
        listener.Prefixes.Add(httpPrefix);
        try
        {
            listener.Start();
        }
        catch
        {
            listener.Close();
            throw;
        }

        var transport = new WebSocketNetTransport(
            isServer: true,
            listener: listener,
            localPort: localPort,
            maxConnections: maxConnections,
            bufferPool: bufferPool,
            ringCapacity: ringCapacity);

        transport._connectionLoop = Task.Run(transport.RunServerAcceptLoopAsync);
        return transport;
    }

    private async Task RunServerAcceptLoopAsync()
    {
        if (_listener is null)
        {
            return;
        }

        while (!_cts.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            if (!context.Request.IsWebSocketRequest)
            {
                context.Response.StatusCode = 400;
                context.Response.Close();
                continue;
            }

            PeerState? slot = TryAllocatePeerSlot();
            if (slot is null)
            {
                context.Response.StatusCode = 503;
                context.Response.Close();
                continue;
            }

            try
            {
                HttpListenerWebSocketContext wsContext = await context.AcceptWebSocketAsync(subProtocol: null).ConfigureAwait(false);
                if (_disposed)
                {
                    wsContext.WebSocket.Dispose();
                    break;
                }
                AttachPeerSocket(slot, wsContext.WebSocket);
            }
            catch (WebSocketException)
            {
                lock (_slotGate)
                {
                    slot.InUse = 0;
                }
            }
            catch (HttpListenerException)
            {
                lock (_slotGate)
                {
                    slot.InUse = 0;
                }
            }
            catch (ObjectDisposedException)
            {
                lock (_slotGate)
                {
                    slot.InUse = 0;
                }

                break;
            }
        }
    }

    private async Task RunClientConnectLoopAsync(Uri serverUri)
    {
        var clientSocket = new ClientWebSocket();
        try
        {
            await clientSocket.ConnectAsync(serverUri, _cts.Token).ConfigureAwait(false);
            if (_disposed)
            {
                clientSocket.Dispose();
                return;
            }

            _peers[1].InUse = 1;
            AttachPeerSocket(_peers[1], clientSocket);
        }
        catch (OperationCanceledException)
        {
            clientSocket.Dispose();
            if (!_disposed)
            {
                _peers[1].ReceiveRing.TryEnqueue(new NetTransportEvent(NetTransportEventKind.Disconnected, _peers[1].ConnectionId, NetChannelKind.Control));
            }
        }
        catch (WebSocketException)
        {
            clientSocket.Dispose();
            if (!_disposed)
            {
                _peers[1].ReceiveRing.TryEnqueue(new NetTransportEvent(NetTransportEventKind.Disconnected, _peers[1].ConnectionId, NetChannelKind.Control));
            }
        }
        catch (ObjectDisposedException)
        {
            clientSocket.Dispose();
        }
    }

    private PeerState? TryAllocatePeerSlot()
    {
        lock (_slotGate)
        {
            for (int i = 1; i < _peers.Length; i++)
            {
                if (_peers[i].InUse == 0)
                {
                    _peers[i].InUse = 1;
                    return _peers[i];
                }
            }

            return null;
        }
    }

    private void AttachPeerSocket(PeerState peer, WebSocket socket)
    {
        // B5: Guarantee clean send queue before attaching a new socket to this slot.
        peer.DrainSendQueue();

        var peerCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        peer.Socket = socket;
        peer.PeerCts = peerCts;
        peer.Active = 1;
        peer.ReceiveRing.TryEnqueue(new NetTransportEvent(NetTransportEventKind.Connected, peer.ConnectionId, NetChannelKind.Control));

        Task sendTask = RunPeerSendLoopAsync(peer, socket, peerCts.Token);
        peer.SendTask = sendTask;
        peer.ReceiveTask = RunPeerReceiveLoopAsync(peer, socket, peerCts, sendTask);
    }

    private async Task RunPeerReceiveLoopAsync(
        PeerState peer,
        WebSocket socket,
        CancellationTokenSource peerCts,
        Task sendTask)
    {
        CancellationToken ct = peerCts.Token;
        try
        {
            while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                int totalBytes = 0;
                bool oversized = false;
                ValueWebSocketReceiveResult result = default;
                do
                {
                    int remaining = peer.RecvScratch.Length - totalBytes;
                    if (remaining <= 0)
                    {
                        // B4: Message exceeded RecvScratch capacity before EndOfMessage — never emit
                        // a truncated frame or leave trailing bytes to be parsed as a new message.
                        oversized = true;
                        break;
                    }

                    result = await socket.ReceiveAsync(peer.RecvScratch.AsMemory(totalBytes, remaining), ct).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        return;
                    }

                    totalBytes += result.Count;
                }
                while (!result.EndOfMessage);

                if (oversized)
                {
                    try
                    {
                        if (socket.State == WebSocketState.Open)
                        {
                            await socket.CloseOutputAsync(
                                WebSocketCloseStatus.MessageTooBig,
                                "Message exceeds transport buffer size.",
                                CancellationToken.None).ConfigureAwait(false);
                        }
                    }
                    catch (WebSocketException)
                    {
                        // The peer may disconnect before the best-effort oversized-frame close reply.
                    }
                    catch (ObjectDisposedException)
                    {
                        // Concurrent shutdown may dispose the socket before its close reply completes.
                    }

                    return;
                }

                if (result.MessageType == WebSocketMessageType.Binary && totalBytes >= FrameHeaderSize)
                {
                    int payloadLength = totalBytes - FrameHeaderSize;
                    if (payloadLength <= _pool.BufferSize && _pool.TryRent(out PacketBuffer buffer))
                    {
                        var channel = (NetChannelKind)peer.RecvScratch[0];
                        peer.RecvScratch.AsSpan(FrameHeaderSize, payloadLength).CopyTo(buffer.BufferSpan);
                        buffer = buffer.WithLength(payloadLength);

                        if (!peer.ReceiveRing.TryEnqueue(new NetTransportEvent(NetTransportEventKind.Data, peer.ConnectionId, channel, buffer)))
                        {
                            buffer.Release();
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Peer cancellation is the expected stop signal; finally performs owner cleanup.
        }
        catch (WebSocketException)
        {
            // The peer disconnected during receive; finally performs owner cleanup.
        }
        catch (ObjectDisposedException)
        {
            // Concurrent shutdown may dispose the socket while receive is pending.
        }
        finally
        {
            // B5 + B6: Stop TrySend first, cancel and await the send loop, drain any stale queued
            // sends, dispose resources, emit Disconnected (sole producer), then release the slot.
            peer.Active = 0;

            try
            {
                await peerCts.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                // Concurrent shutdown may dispose the cancellation source before cleanup reaches it.
            }

            try
            {
                await sendTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The peer send loop is cancelled as part of normal connection teardown.
            }
            catch (WebSocketException)
            {
                // A failed peer send is handled as a disconnect while cleanup continues.
            }
            catch (ObjectDisposedException)
            {
                // Teardown may dispose the socket before the send task has fully unwound.
            }

            peer.DrainSendQueue();

            try
            {
                socket.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // The receive loop may have already disposed the socket during connection teardown.
            }

            try
            {
                peerCts.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // The receive loop may have already disposed the cancellation source during teardown.
            }

            if (!_disposed)
            {
                peer.ReceiveRing.TryEnqueue(new NetTransportEvent(NetTransportEventKind.Disconnected, peer.ConnectionId, NetChannelKind.Control));
            }

            lock (_slotGate)
            {
                if (ReferenceEquals(peer.Socket, socket))
                {
                    peer.Socket = null;
                    peer.PeerCts = null;
                    peer.SendTask = null;
                    peer.InUse = 0;
                }
            }
        }
    }

    private static async Task RunPeerSendLoopAsync(PeerState peer, WebSocket socket, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                await peer.SendSignal.WaitAsync(ct).ConfigureAwait(false);

                while (!ct.IsCancellationRequested && peer.SendRing.TryDequeue(out PacketBuffer buffer))
                {
                    int len = buffer.Length;
                    try
                    {
                        buffer.Payload.CopyTo(peer.SendScratch);
                    }
                    finally
                    {
                        buffer.Release();
                    }

                    if (socket.State == WebSocketState.Open)
                    {
                        await socket.SendAsync(
                            peer.SendScratch.AsMemory(0, len),
                            WebSocketMessageType.Binary,
                            endOfMessage: true,
                            ct).ConfigureAwait(false);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Peer cancellation is the expected way to stop the send loop.
        }
        catch (WebSocketException)
        {
            // A failed peer send ends this loop; its owner reports the disconnection.
        }
        catch (ObjectDisposedException)
        {
            // Connection teardown may dispose the socket while the send loop is pending.
        }
    }

    private static int FindFreeLoopbackPort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        try
        {
            return ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        finally
        {
            probe.Stop();
        }
    }
}
