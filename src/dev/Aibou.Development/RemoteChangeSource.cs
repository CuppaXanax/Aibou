using System.Collections.Concurrent;
using System.Net.WebSockets;
using Aibou.Core.Reload;

namespace Aibou.Development;

/// <summary>
/// Connects to a development PC's <see cref="RemoteAssetPushServer"/> over WebSockets, receives binary
/// <see cref="RemoteAssetRelayProtocol"/> asset frames on a background loop, and enqueues them into a lock-free
/// queue drained on the main thread with zero allocations when idle.
/// </summary>
public sealed class RemoteChangeSource : IChangeSource, IDisposable, IAsyncDisposable
{
    private static readonly TimeSpan DefaultReconnectDelay = TimeSpan.FromSeconds(1);

    private readonly ConcurrentQueue<AssetChange> _queue = new();
    private readonly TimeSpan _reconnectDelay;
    private readonly TimeProvider _timeProvider;
    private readonly object _stateLock = new();
    private TaskCompletionSource _connectedSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationTokenSource? _cts;
    private Task? _receiveLoopTask;
    private Task? _disposeTask;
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
    /// <param name="timeProvider">Optional clock used for reconnection delays. Defaults to <see cref="TimeProvider.System"/>.</param>
    public RemoteChangeSource(Uri endpoint, TimeSpan? reconnectDelay = null, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        TimeSpan effectiveDelay = reconnectDelay ?? DefaultReconnectDelay;
        if (effectiveDelay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(reconnectDelay), "Reconnect delay cannot be negative.");
        }

        Endpoint = endpoint;
        _reconnectDelay = effectiveDelay;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Starts the background WebSocket connection and receive loop.
    /// </summary>
    public void Start()
    {
        lock (_stateLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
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
        TaskCompletionSource signal;
        lock (_stateLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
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
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    /// <summary>Asynchronously stops the receive loop and releases its cancellation resources.</summary>
    public ValueTask DisposeAsync()
    {
        CancellationTokenSource? cts;
        Task? loopTask;
        TaskCompletionSource completion;
        lock (_stateLock)
        {
            if (_disposeTask is not null)
            {
                return new ValueTask(_disposeTask);
            }

            _disposed = true;
            _isConnected = false;
            _connectedSignal.TrySetCanceled();
            cts = _cts;
            loopTask = _receiveLoopTask;
            _cts = null;
            _receiveLoopTask = null;
            completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _disposeTask = completion.Task;
        }

#pragma warning disable AIBOU014 // All callers join the same disposal completion, published under the gate before cancellation begins.
        _ = CompleteDisposeAsync(cts, loopTask, completion);
#pragma warning restore AIBOU014
        return new ValueTask(completion.Task);
    }

    private static async Task CompleteDisposeAsync(
        CancellationTokenSource? cts,
        Task? loopTask,
        TaskCompletionSource completion)
    {
        try
        {
            if (cts is not null)
            {
                await cts.CancelAsync().ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Cancellation is expected while stopping the reconnecting change source.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // A failed background loop must not prevent disposal from signaling completion.
        }

        try
        {
            if (loopTask is not null)
            {
                await loopTask.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Cancellation is expected while stopping the reconnecting change source.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // A failed background loop must not prevent disposal from signaling completion.
        }
        finally
        {
            cts?.Dispose();
        }

        completion.TrySetResult();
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
                // A lost remote connection is retried by the enclosing reconnect loop.
            }
            catch (IOException)
            {
                // A transient network read failure is retried by the enclosing reconnect loop.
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
                await Task.Delay(_reconnectDelay, _timeProvider, cancellationToken).ConfigureAwait(false);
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
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _isConnected = connected;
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
