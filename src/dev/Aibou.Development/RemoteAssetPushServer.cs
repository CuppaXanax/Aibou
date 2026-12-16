using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using Aibou.Core.Reload;

namespace Aibou.Development;

/// <summary>
/// Hosts a lightweight WebSocket asset push server on the development PC that watches local content files
/// via <see cref="FileSystemChangeSource"/> and broadcasts binary <see cref="RemoteAssetRelayProtocol"/> frames
/// to connected remote devices (console dev kits, mobile/XR headsets, and browser clients).
/// </summary>
public sealed class RemoteAssetPushServer : IDisposable, IAsyncDisposable
{
    private static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan ReadRetryDelay = TimeSpan.FromMilliseconds(15);

    private readonly string? _contentRoot;
    private readonly TimeSpan? _debounceWindow;
    private readonly TimeSpan _pollInterval;
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<int, ClientConnection> _clients = new();
    private readonly ConcurrentDictionary<int, Task> _clientMonitorTasks = new();
    private readonly object _stateLock = new();
    private HttpListener? _listener;
    private FileSystemChangeSource? _watcher;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoopTask;
    private Task? _watchLoopTask;
    private Task? _disposeTask;
    private int _nextClientId;
    private bool _disposed;

    /// <summary>
    /// Gets the HTTP listener prefix bound by this server (for example <c>http://localhost:5179/aibou-reload/</c>).
    /// </summary>
    public string Prefix { get; }

    /// <summary>
    /// Gets a value indicating whether the server is actively listening for WebSocket connections.
    /// </summary>
    public bool IsListening => _listener is { IsListening: true } && !_disposed;

    /// <summary>
    /// Gets the number of currently connected remote WebSocket clients.
    /// </summary>
    public int ConnectedClientCount => _clients.Count;

    /// <summary>
    /// Initializes a new instance of <see cref="RemoteAssetPushServer"/>.
    /// </summary>
    /// <param name="contentRoot">Optional local content directory to watch and push automatically on file edits.</param>
    /// <param name="prefix">The HTTP listener URI prefix ending with <c>'/'</c>. Defaults to <c>http://localhost:5179/aibou-reload/</c>.</param>
    /// <param name="debounceWindow">Optional debounce window for local filesystem events.</param>
    /// <param name="pollInterval">Optional polling interval for draining local filesystem events. Defaults to 50 ms.</param>
    /// <param name="timeProvider">Optional clock used for polling delays. Defaults to <see cref="TimeProvider.System"/>.</param>
    public RemoteAssetPushServer(
        string? contentRoot = null,
        string prefix = "http://localhost:5179/aibou-reload/",
        TimeSpan? debounceWindow = null,
        TimeSpan? pollInterval = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);

        TimeSpan effectivePoll = pollInterval ?? DefaultPollInterval;
        if (effectivePoll <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(pollInterval), "Poll interval must be positive.");
        }

        _contentRoot = string.IsNullOrWhiteSpace(contentRoot) ? null : Path.GetFullPath(contentRoot);
        _debounceWindow = debounceWindow;
        _pollInterval = effectivePoll;
        _timeProvider = timeProvider ?? TimeProvider.System;
        Prefix = prefix[^1] == '/' ? prefix : prefix + "/";
    }

    /// <summary>
    /// Starts listening for incoming WebSocket connections and watching <c>contentRoot</c> when configured.
    /// </summary>
    public void Start()
    {
        if (OperatingSystem.IsBrowser())
        {
            throw new PlatformNotSupportedException("RemoteAssetPushServer cannot listen on browser platforms.");
        }

        lock (_stateLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_listener is not null)
            {
                return;
            }

            var cts = new CancellationTokenSource();
            var listener = new HttpListener();
            listener.Prefixes.Add(Prefix);
            listener.Start();

            _cts = cts;
            _listener = listener;
            _acceptLoopTask = Task.Run(() => AcceptLoopAsync(listener, cts.Token), cts.Token);

            if (!string.IsNullOrEmpty(_contentRoot) && Directory.Exists(_contentRoot))
            {
                var watcher = new FileSystemChangeSource(_contentRoot, _debounceWindow, timeProvider: _timeProvider);
                _watcher = watcher;
                _watchLoopTask = Task.Run(() => WatchLoopAsync(watcher, _contentRoot, cts.Token), cts.Token);
            }
        }
    }

    /// <summary>
    /// Encodes and broadcasts a modified asset payload to all connected remote clients.
    /// </summary>
    /// <param name="kind">The category of the changed asset.</param>
    /// <param name="uri">The normalized logical asset URI.</param>
    /// <param name="payload">The raw asset bytes to deliver.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of connected clients to which the frame was successfully sent.</returns>
    public async Task<int> PushAssetAsync(
        AssetKind kind,
        string uri,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);

        byte[] frame = RemoteAssetRelayProtocol.Encode(kind, uri, payload.Span);
        int delivered = 0;

        foreach (KeyValuePair<int, ClientConnection> entry in _clients)
        {
            ClientConnection client = entry.Value;
            if (client.Socket.State != WebSocketState.Open)
            {
                RemoveClient(entry.Key);
                continue;
            }

            bool sent = await client.TrySendAsync(frame, cancellationToken).ConfigureAwait(false);
            if (sent)
            {
                delivered++;
            }
            else
            {
                RemoveClient(entry.Key);
            }
        }

        return delivered;
    }

    /// <inheritdoc />
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    /// <summary>Asynchronously stops server loops and releases client connections.</summary>
    public ValueTask DisposeAsync()
    {
        CancellationTokenSource? cts;
        HttpListener? listener;
        FileSystemChangeSource? watcher;
        Task? acceptLoopTask;
        Task? watchLoopTask;
        TaskCompletionSource completion;
        lock (_stateLock)
        {
            if (_disposeTask is not null)
            {
                return new ValueTask(_disposeTask);
            }

            _disposed = true;
            cts = _cts;
            listener = _listener;
            watcher = _watcher;
            acceptLoopTask = _acceptLoopTask;
            watchLoopTask = _watchLoopTask;
            _cts = null;
            _listener = null;
            _watcher = null;
            _acceptLoopTask = null;
            _watchLoopTask = null;
            completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _disposeTask = completion.Task;
        }

#pragma warning disable AIBOU014 // The shared disposal task is published before cancellation; the helper forwards completion and failures to it.
        _ = CompleteDisposeAsync(cts, listener, watcher, acceptLoopTask, watchLoopTask, completion);
#pragma warning restore AIBOU014
        return new ValueTask(completion.Task);
    }

    private async Task CompleteDisposeAsync(
        CancellationTokenSource? cts,
        HttpListener? listener,
        FileSystemChangeSource? watcher,
        Task? acceptLoopTask,
        Task? watchLoopTask,
        TaskCompletionSource completion)
    {
        try
        {
            try
            {
                if (cts is not null)
                {
                    await cts.CancelAsync().ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                // Cleanup continues to stop the listener and await its loops despite cancellation-source races.
            }

            if (listener is not null)
            {
                try
                {
                    listener.Stop();
                }
                catch (ObjectDisposedException)
                {
                    // Concurrent shutdown already cancelled and disposed this source.
                }
                catch (HttpListenerException)
                {
                    // The listener has already transitioned to stopped during shutdown.
                }

                listener.Close();
            }

            watcher?.Dispose();
            await WaitQuietlyAsync(acceptLoopTask).ConfigureAwait(false);
            await WaitQuietlyAsync(watchLoopTask).ConfigureAwait(false);

            foreach (KeyValuePair<int, ClientConnection> entry in _clients)
            {
                if (_clients.TryRemove(entry.Key, out ClientConnection? client))
                {
                    client.Dispose();
                }
            }

            Task[] monitorTasks = _clientMonitorTasks.Values.ToArray();
            if (monitorTasks.Length > 0)
            {
                await WaitQuietlyAsync(Task.WhenAll(monitorTasks)).ConfigureAwait(false);
            }

            completion.TrySetResult();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            completion.TrySetException(ex);
        }
        finally
        {
            cts?.Dispose();
        }
    }

    private async Task AcceptLoopAsync(HttpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            HttpListenerWebSocketContext? wsContext =
                await AcceptWebSocketHandshakeAsync(context).ConfigureAwait(false);

            if (wsContext is null)
            {
                continue;
            }

            int id = Interlocked.Increment(ref _nextClientId);
            var client = new ClientConnection(wsContext.WebSocket);
            _clients[id] = client;
            Task monitorTask = Task.Run(() => MonitorClientDisconnectAsync(id, client, cancellationToken), cancellationToken);
            _clientMonitorTasks[id] = monitorTask;
            if (monitorTask.IsCompleted)
            {
                _clientMonitorTasks.TryRemove(id, out _);
            }
        }
    }

    private static async Task<HttpListenerWebSocketContext?> AcceptWebSocketHandshakeAsync(HttpListenerContext context)
    {
        using Activity? activity = DevelopmentDiagnostics.StartPushHandshake(context.Request);
        if (!context.Request.IsWebSocketRequest)
        {
            context.Response.StatusCode = (int)HttpStatusCode.BadRequest;
            DevelopmentDiagnostics.RecordPushHandshakeOutcome(
                activity,
                (int)HttpStatusCode.BadRequest,
                "rejected");
            context.Response.Close();
            return null;
        }

        try
        {
            HttpListenerWebSocketContext wsContext =
                await context.AcceptWebSocketAsync(subProtocol: null).ConfigureAwait(false);
            DevelopmentDiagnostics.RecordPushHandshakeOutcome(
                activity,
                (int)HttpStatusCode.SwitchingProtocols,
                "success");
            return wsContext;
        }
        catch (WebSocketException ex)
        {
            context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
            DevelopmentDiagnostics.RecordPushHandshakeOutcome(
                activity,
                (int)HttpStatusCode.InternalServerError,
                "error",
                ex);
            context.Response.Close();
            return null;
        }
        catch (HttpListenerException ex)
        {
            DevelopmentDiagnostics.RecordPushHandshakeOutcome(
                activity,
                (int)HttpStatusCode.InternalServerError,
                "error",
                ex);
            return null;
        }
        catch (Exception ex)
        {
            DevelopmentDiagnostics.RecordPushHandshakeOutcome(
                activity,
                (int)HttpStatusCode.InternalServerError,
                "error",
                ex);
            throw;
        }
    }

    private async Task MonitorClientDisconnectAsync(int clientId, ClientConnection client, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[256];
        try
        {
            while (!cancellationToken.IsCancellationRequested && client.Socket.State == WebSocketState.Open)
            {
                WebSocketReceiveResult result = await client.Socket
                    .ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken)
                    .ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The server cancellation token is the normal signal to end this client monitor.
        }
        catch (WebSocketException)
        {
            // A disconnected peer ends its monitor; RemoveClient performs the cleanup below.
        }
        catch (ObjectDisposedException)
        {
            // The socket may be disposed concurrently while the monitor exits.
        }
        finally
        {
            RemoveClient(clientId);
            _clientMonitorTasks.TryRemove(clientId, out _);
        }
    }

    private async Task WatchLoopAsync(FileSystemChangeSource watcher, string contentRoot, CancellationToken cancellationToken)
    {
        var pendingChanges = new List<AssetChange>();
        Action<AssetChange> collect = change => pendingChanges.Add(change);

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_pollInterval, _timeProvider, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            pendingChanges.Clear();
            watcher.DrainChanges(collect);

            for (int i = 0; i < pendingChanges.Count; i++)
            {
                AssetChange change = pendingChanges[i];
                if (string.IsNullOrWhiteSpace(change.Uri) || _clients.IsEmpty)
                {
                    continue;
                }

                string fullPath = Path.Combine(contentRoot, change.Uri.Replace('/', Path.DirectorySeparatorChar));
                byte[]? bytes = await TryReadFileBytesWithRetryAsync(fullPath, cancellationToken).ConfigureAwait(false);
                if (bytes is not null)
                {
                    await PushAssetAsync(change.Kind, change.Uri, bytes, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    private async Task<byte[]?> TryReadFileBytesWithRetryAsync(string fullPath, CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            if (cancellationToken.IsCancellationRequested || !File.Exists(fullPath))
            {
                return null;
            }

            try
            {
                await using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                byte[] data = new byte[stream.Length];
                int offset = 0;
                while (offset < data.Length)
                {
                    int read = await stream.ReadAsync(data.AsMemory(offset, data.Length - offset), cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    offset += read;
                }

                return offset == data.Length ? data : data[..offset];
            }
            catch (IOException)
            {
                try
                {
                    await Task.Delay(ReadRetryDelay, _timeProvider, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return null;
                }
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        return null;
    }

    private void RemoveClient(int clientId)
    {
        if (_clients.TryRemove(clientId, out ClientConnection? client))
        {
            client.Dispose();
        }
    }

    private static async Task WaitQuietlyAsync(Task? task)
    {
        if (task is null)
        {
            return;
        }

        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Disposal must finish and signal completion even when a background loop faults.
        }
    }

    private sealed class ClientConnection : IDisposable
    {
        private readonly SemaphoreSlim _sendLock = new(1, 1);
        private bool _disposed;

        public WebSocket Socket { get; }

        public ClientConnection(WebSocket socket)
        {
            Socket = socket;
        }

        public async Task<bool> TrySendAsync(byte[] frame, CancellationToken cancellationToken)
        {
            if (_disposed)
            {
                return false;
            }

            try
            {
                await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    if (_disposed || Socket.State != WebSocketState.Open)
                    {
                        return false;
                    }

                    await Socket.SendAsync(
                        new ArraySegment<byte>(frame),
                        WebSocketMessageType.Binary,
                        endOfMessage: true,
                        cancellationToken).ConfigureAwait(false);
                    return true;
                }
                finally
                {
                    _sendLock.Release();
                }
            }
            catch (WebSocketException)
            {
                return false;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                Socket.Abort();
            }
            catch (ObjectDisposedException)
            {
                // The client may close concurrently with server-side removal.
            }

            Socket.Dispose();
            _sendLock.Dispose();
        }
    }
}
