namespace Aibou.Networking;

/// <summary>
/// Specifies the delivery channel class for a network packet sent through <see cref="INetTransport"/>.
/// </summary>
public enum NetChannelKind : byte
{
    /// <summary>
    /// Best-effort unreliable delivery without ordering guarantees; used for self-healing replication snapshots and redundant inputs.
    /// </summary>
    Unreliable = 0,

    /// <summary>
    /// Reliable, in-order delivery for discrete gameplay events and fragmented blobs.
    /// </summary>
    ReliableOrdered = 1,

    /// <summary>
    /// Control-plane signaling channel for handshakes, acknowledgments, and disconnect notices.
    /// </summary>
    Control = 2
}
