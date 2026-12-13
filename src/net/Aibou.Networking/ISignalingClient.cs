namespace Aibou.Networking;

/// <summary>
/// Defines an AOT-safe out-of-band signaling client contract for WebRTC SDP offer/answer exchange, ICE candidate trickling, and time-limited TURN credential acquisition.
/// </summary>
public interface ISignalingClient : IDisposable
{
    /// <summary>
    /// Gets the local peer identifier assigned for the active signaling session.
    /// </summary>
    string LocalPeerId { get; }

    /// <summary>
    /// Gets a value indicating whether the signaling channel is currently connected.
    /// </summary>
    bool IsConnected { get; }

    /// <summary>
    /// Connects to the signaling rendezvous endpoint for the specified session.
    /// </summary>
    ValueTask ConnectAsync(Uri endpoint, string sessionId, string authToken, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends a signaling message to another peer or to the session room.
    /// </summary>
    ValueTask SendAsync(SignalingMessage message, CancellationToken cancellationToken = default);

    /// <summary>
    /// Attempts to dequeue the next received <see cref="SignalingMessage"/> without blocking.
    /// </summary>
    bool TryDequeueMessage(out SignalingMessage message);

    /// <summary>
    /// Requests a fresh time-limited <see cref="TurnCredential"/> for relay-assisted NAT traversal.
    /// </summary>
    ValueTask<TurnCredential> RequestTurnCredentialAsync(CancellationToken cancellationToken = default);
}
