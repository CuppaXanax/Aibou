namespace Aibou.Networking;

/// <summary>
/// Represents an out-of-band WebRTC signaling envelope exchanged between peers via an <see cref="ISignalingClient"/>.
/// </summary>
/// <param name="Kind">The signaling message kind (SDP offer/answer, ICE candidate, peer lifecycle, or host migration).</param>
/// <param name="SenderPeerId">The identifier of the peer that originated this message.</param>
/// <param name="TargetPeerId">The identifier of the target peer, or empty for session-wide broadcasts.</param>
/// <param name="Payload">The serialized SDP, ICE candidate, or migration metadata payload.</param>
public readonly record struct SignalingMessage(
    SignalingMessageKind Kind,
    string SenderPeerId,
    string TargetPeerId,
    string Payload)
{
    /// <summary>Initializes a signaling message with optional protocol metadata such as an ICE SDP media ID.</summary>
    public SignalingMessage(
        SignalingMessageKind kind,
        string senderPeerId,
        string targetPeerId,
        string payload,
        string? metadata)
        : this(kind, senderPeerId, targetPeerId, payload)
    {
        Metadata = metadata;
    }

    /// <summary>Gets optional protocol metadata accompanying the payload.</summary>
    public string? Metadata { get; init; }
}
