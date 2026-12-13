namespace Aibou.Networking;

/// <summary>
/// Classifies out-of-band WebRTC signaling messages exchanged through an <see cref="ISignalingClient"/>.
/// </summary>
public enum SignalingMessageKind : byte
{
    /// <summary>An SDP session offer sent by the initiating peer.</summary>
    Offer = 0,

    /// <summary>An SDP session answer sent in response to an offer.</summary>
    Answer = 1,

    /// <summary>A trickled ICE candidate discovered by a peer.</summary>
    IceCandidate = 2,

    /// <summary>Notification that a peer joined the signaling session.</summary>
    PeerJoined = 3,

    /// <summary>Notification that a peer left the signaling session.</summary>
    PeerLeft = 4,

    /// <summary>Notification that session host authority is migrating to a newly elected backup peer.</summary>
    HostMigration = 5
}
