using System.Collections.Concurrent;
using System.Net.WebSockets;
using Aibou.Core.Reload;

namespace Aibou.Development;

/// <summary>
/// Connects to a development PC's <see cref="RemoteAssetPushServer"/> over WebSockets, receives binary
/// <see cref="RemoteAssetRelayProtocol"/> asset frames on a background loop, and enqueues them into a lock-free
/// queue drained on the main thread with zero allocations when idle.
/// </summary>
public sealed class RemoteChangeSource : IChangeSource, IDisposable
{
    private static readonly TimeSpan DefaultReconnectDelay = TimeSpan.FromSeconds(1);

    private readonly ConcurrentQueue<AssetChange> _queue = new();
    private readonly TimeSpan _reconnectDelay;
    private readonly object _stateLock = new();
    private TaskCompletionSource _connectedSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationTokenSource? _cts;
    private Task? _receiveLoopTask;
    private volatile bool _isConnected;
    private bool _disposed;

    /// <summary>
    /// Gets the WebSocket endpoint URI (for example <c>ws://localhost:5179/aibou-reload/</c>).
    /// </summary>
    public Uri Endpoint { get; }

    /// <summary>
    /// Gets a value indicating whether the WebSocket client is currently connected to <see cref="Endpoint"/>.
    /// </summary>
    public bool IsConnected => _isConnected;

    /// <summary>
    /// Initializes a new instance of <see cref="RemoteChangeSource"/>.
    /// </summary>
    /// <param name="endpoint">The WebSocket endpoint URI of the remote asset push server.</param>
    /// <param name="reconnectDelay">Optional delay between reconnection attempts after disconnect. Defaults to 1 second.</param>
    public RemoteChangeSource(Uri endpoint, TimeSpan? reconnectDelay = null)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        TimeSpan effectiveDelay = reconnectDelay ?? DefaultReconnectDelay;
        if (effectiveDelay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(reconnectDelay), "Reconnect delay cannot be negative.");
        }

        Endpoint = endpoint;
        _reconnectDelay = effectiveDelay;
    }

    /// <summary>
    /// Starts the background WebSocket connection and receive loop.
    /// </summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        lock (_stateLock)
        {
            if (_receiveLoopTask is not null)
            {
                return;
            }

            var cts = new CancellationTokenSource();
            _cts = cts;
            _receiveLoopTask = Task.Run(() => ReceiveLoopAsync(cts.Token), cts.Token);
        }
    }

    /// <summary>
    /// Returns a task that completes once the client has established a WebSocket connection to <see cref="Endpoint"/>.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when connected.</returns>
    public Task WaitForConnectedAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_isConnected)
        {
            return Task.CompletedTask;
        }

        TaskCompletionSource signal;
        lock (_stateLock)
        {
            signal = _connectedSignal;
        }

        return signal.Task.WaitAsync(cancellationToken);
    }

    /// <inheritdoc />
    public void DrainChanges(Action<AssetChange> onChange)
    {
        ArgumentNullException.ThrowIfNull(onChange);

        if (_queue.IsEmpty)
        {
            return;
        }

        while (_queue.TryDequeue(out AssetChange change))
        {
            onChange(change);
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
        _isConnected = false;

        CancellationTokenSource? cts;
        Task? loopTask;
        lock (_stateLock)
        {
            cts = _cts;
            loopTask = _receiveLoopTask;
            _cts = null;
            _receiveLoopTask = null;
        }

        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        if (loopTask is not null)
        {
            try
            {
                _ = loopTask.Wait(TimeSpan.FromMilliseconds(250));
            }
            catch (AggregateException)
            {
            }
        }

        cts?.Dispose();
    }

    private async Task ReceiveLoopAsync(CancellationToken cancellationToken)
    {
        byte[] receiveBuffer = new byte[16 * 1024];

        while (!cancellationToken.IsCancellationRequested)
        {
            using var socket = new ClientWebSocket();
            try
            {
                await socket.ConnectAsync(Endpoint, cancellationToken).ConfigureAwait(false);
                SetConnected(true);

                await ReadMessagesAsync(socket, receiveBuffer, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (WebSocketException)
            {
            }
            catch (IOException)
            {
            }
            finally
            {
                SetConnected(false);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                await Task.Delay(_reconnectDelay, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task ReadMessagesAsync(ClientWebSocket socket, byte[] receiveBuffer, CancellationToken cancellationToken)
    {
        using var messageBuffer = new MemoryStream();

        while (!cancellationToken.IsCancellationRequested && socket.State == WebSocketState.Open)
        {
            messageBuffer.SetLength(0);
            WebSocketReceiveResult result;
            do
            {
                result = await socket
                    .ReceiveAsync(new ArraySegment<byte>(receiveBuffer), cancellationToken)
                    .ConfigureAwait(false);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                if (result.Count > 0)
                {
                    await messageBuffer.WriteAsync(receiveBuffer.AsMemory(0, result.Count), cancellationToken).ConfigureAwait(false);
                }
            }
            while (!result.EndOfMessage);

            if (result.MessageType != WebSocketMessageType.Binary || messageBuffer.Length == 0)
            {
                continue;
            }

            byte[] frameBytes = messageBuffer.ToArray();
            if (RemoteAssetRelayProtocol.TryDecode(frameBytes, out AssetKind kind, out string uri, out ReadOnlyMemory<byte> payload))
            {
                _queue.Enqueue(new AssetChange(kind, 0u, 0u, uri, payload));
            }
        }
    }

    private void SetConnected(bool connected)
    {
        _isConnected = connected;
        lock (_stateLock)
        {
            if (connected)
            {
                _ = _connectedSignal.TrySetResult();
            }
            else if (_connectedSignal.Task.IsCompleted)
            {
                _connectedSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }
    }
}
