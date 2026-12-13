namespace Aibou.Networking;

/// <summary>
/// Identifies the kind of event produced by <see cref="INetTransport.TryPollEvent"/>.
/// </summary>
public enum NetTransportEventKind : byte
{
    /// <summary>
    /// A peer connection has been established.
    /// </summary>
    Connected = 0,

    /// <summary>
    /// A peer connection has been closed or lost.
    /// </summary>
    Disconnected = 1,

    /// <summary>
    /// A packet payload has arrived from a peer and is stored in <see cref="NetTransportEvent.Packet"/>.
    /// </summary>
    Data = 2
}
