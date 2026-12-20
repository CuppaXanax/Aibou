using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;

namespace Aibou.Networking;

/// <summary>
/// WebSocket signaling client implementing the documented JSON rendezvous protocol and TURN credential exchange.
/// </summary>
public sealed class WebSocketSignalingClient : ISignalingClient
{
    private const int MaxEnvelopeBytes = 64 * 1024;
    private readonly ClientWebSocket _socket = new();
    private readonly ConcurrentQueue<SignalingMessage> _messages = new();
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource _connectFinished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource<string>? _joined;
    private TaskCompletionSource<TurnCredential>? _turnCredential;
    private Task? _receiveLoop;
    private Task? _disposeTask;
    private string? _sessionId;
    private int _disposed;
    private int _connectStarted;

    /// <summary>Initializes a signaling client backed by a WebSocket connection.</summary>
    public WebSocketSignalingClient()
    {
    }

    /// <inheritdoc />
    public string LocalPeerId { get; private set; } = string.Empty;

    /// <inheritdoc />
    public bool IsConnected => Volatile.Read(ref _disposed) == 0 && _socket.State == WebSocketState.Open;

    /// <inheritdoc />
    public async ValueTask ConnectAsync(Uri endpoint, string sessionId, string authToken, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(authToken);
        if (endpoint.Scheme is not ("ws" or "wss") || (endpoint.Scheme == "ws" && !endpoint.IsLoopback))
        {
            throw new ArgumentException("Signaling endpoints must use wss://, except for loopback development endpoints.", nameof(endpoint));
        }

        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Interlocked.Exchange(ref _connectStarted, 1) != 0)
        {
            throw new InvalidOperationException("This signaling client is already connected or has been used.");
        }

        if (Volatile.Read(ref _disposed) != 0)
        {
            _connectFinished.TrySetResult();
            throw new ObjectDisposedException(nameof(WebSocketSignalingClient));
        }

        if (_socket.State != WebSocketState.None)
        {
            _connectFinished.TrySetResult();
            throw new InvalidOperationException("This signaling client is already connected or has been used.");
        }

        _sessionId = sessionId;
        _joined = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await _socket.ConnectAsync(endpoint, cancellationToken).ConfigureAwait(false);
            _receiveLoop = ReceiveLoopAsync(_stop.Token);
            await SendEnvelopeAsync(new SignalingWireEnvelope("join", sessionId, authToken), cancellationToken).ConfigureAwait(false);
            LocalPeerId = await _joined.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _connectFinished.TrySetResult();
        }
    }

    /// <inheritdoc />
    public async ValueTask SendAsync(SignalingMessage message, CancellationToken cancellationToken = default)
    {
        if (!IsConnected)
        {
            throw new InvalidOperationException("The signaling connection is not open.");
        }

        if (string.IsNullOrWhiteSpace(message.SenderPeerId) ||
            !string.Equals(message.SenderPeerId, LocalPeerId, StringComparison.Ordinal))
        {
            throw new ArgumentException("A signaling message must identify this client's local peer ID as its sender.", nameof(message));
        }

        await SendEnvelopeAsync(new SignalingWireEnvelope(
            "signal",
            _sessionId,
            SenderPeerId: message.SenderPeerId,
            TargetPeerId: message.TargetPeerId,
            MessageKind: (int)message.Kind,
            Payload: message.Payload,
            Metadata: message.Metadata), cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public bool TryDequeueMessage(out SignalingMessage message) => _messages.TryDequeue(out message);

    /// <inheritdoc />
    public async ValueTask<TurnCredential> RequestTurnCredentialAsync(CancellationToken cancellationToken = default)
    {
        if (!IsConnected)
        {
            throw new InvalidOperationException("The signaling connection is not open.");
        }

        var completion = new TaskCompletionSource<TurnCredential>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _turnCredential, completion, null) is not null)
        {
            throw new InvalidOperationException("A TURN credential request is already in progress.");
        }

        try
        {
            await SendEnvelopeAsync(new SignalingWireEnvelope("turn-credential-request", _sessionId), cancellationToken).ConfigureAwait(false);
            return await completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.CompareExchange(ref _turnCredential, null, completion);
        }
    }

    private async Task SendEnvelopeAsync(SignalingWireEnvelope envelope, CancellationToken cancellationToken)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(envelope, SignalingJsonContext.Default.SignalingWireEnvelope);
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
        await _sendGate.WaitAsync(linkedCancellation.Token).ConfigureAwait(false);
        try
        {
            await _socket.SendAsync(bytes, WebSocketMessageType.Text, true, linkedCancellation.Token).ConfigureAwait(false);
        }
        finally
        {
            _sendGate.Release();
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[MaxEnvelopeBytes];
        try
        {
            while (!cancellationToken.IsCancellationRequested && _socket.State == WebSocketState.Open)
            {
                ValueWebSocketReceiveResult result = await _socket.ReceiveAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }

                if (result.MessageType != WebSocketMessageType.Text)
                {
                    while (!result.EndOfMessage)
                    {
                        result = await _socket.ReceiveAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                    }

                    continue;
                }

                if (result.EndOfMessage && result.Count == 0)
                {
                    continue;
                }

                int length = result.Count;
                while (!result.EndOfMessage)
                {
                    if (length == buffer.Length)
                    {
                        throw new InvalidDataException("A signaling message exceeded the configured maximum size.");
                    }

                    result = await _socket.ReceiveAsync(buffer.AsMemory(length), cancellationToken).ConfigureAwait(false);
                    length += result.Count;
                }

                SignalingWireEnvelope? envelope = JsonSerializer.Deserialize(
                    buffer.AsSpan(0, length),
                    SignalingJsonContext.Default.SignalingWireEnvelope);
                if (envelope is not null)
                {
                    ProcessEnvelope(envelope);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _joined?.TrySetCanceled(cancellationToken);
            _turnCredential?.TrySetCanceled(cancellationToken);
        }
        catch (Exception exception) when (exception is WebSocketException or JsonException or InvalidDataException or IOException or ObjectDisposedException)
        {
            _joined?.TrySetException(exception);
            _turnCredential?.TrySetException(exception);
        }
        finally
        {
            _joined?.TrySetException(new WebSocketException("The signaling connection closed before the session joined."));
            _turnCredential?.TrySetException(new WebSocketException("The signaling connection closed while requesting TURN credentials."));
        }
    }

    private void ProcessEnvelope(SignalingWireEnvelope envelope)
    {
        if (envelope.Kind == "joined" && !string.IsNullOrWhiteSpace(envelope.PeerId))
        {
            _joined?.TrySetResult(envelope.PeerId);
            return;
        }

        if (envelope.Kind == "turn-credential")
        {
            if (envelope.Username is null || envelope.Password is null || envelope.ExpiresAtUtc is null || envelope.RelayUrl is null ||
                !DateTimeOffset.TryParse(envelope.ExpiresAtUtc, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out DateTimeOffset expiresAt))
            {
                _turnCredential?.TrySetException(new InvalidDataException("The signaling server returned an invalid TURN credential."));
                return;
            }

            _turnCredential?.TrySetResult(new TurnCredential(envelope.Username, envelope.Password, expiresAt, envelope.RelayUrl));
            return;
        }

        if (envelope.Kind == "signal" && envelope.MessageKind is int rawKind &&
            rawKind is >= byte.MinValue and <= byte.MaxValue &&
            Enum.IsDefined((SignalingMessageKind)rawKind) &&
            envelope.SenderPeerId is not null &&
            envelope.TargetPeerId is not null &&
            envelope.Payload is not null)
        {
            _messages.Enqueue(new SignalingMessage(
                (SignalingMessageKind)rawKind,
                envelope.SenderPeerId,
                envelope.TargetPeerId,
                envelope.Payload,
                envelope.Metadata));
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _stop.Cancel();
        _socket.Abort();
        _socket.Dispose();
        _disposeTask = DisposeResourcesAsync();
    }

    private async Task DisposeResourcesAsync()
    {
        if (Volatile.Read(ref _connectStarted) != 0)
        {
            await _connectFinished.Task.ConfigureAwait(false);
        }

        if (_receiveLoop is Task receiveLoop)
        {
            try
            {
                await receiveLoop.ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is WebSocketException or IOException or ObjectDisposedException or OperationCanceledException)
            {
                // Closing the socket may fault the receive loop; continue releasing resources.
            }
        }

        await _sendGate.WaitAsync().ConfigureAwait(false);
        _sendGate.Release();
        _sendGate.Dispose();
        _stop.Dispose();
    }
}
