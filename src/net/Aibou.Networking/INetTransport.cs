namespace Aibou.Networking;

/// <summary>
/// Defines a single-threaded, poll-based network transport contract that works identically on desktop, dedicated Linux servers, and single-threaded browser WASM.
/// </summary>
public interface INetTransport : IDisposable
{
    /// <summary>
    /// Gets a value indicating whether this transport endpoint acts as a server accepting client connections.
    /// </summary>
    bool IsServer { get; }

    /// <summary>
    /// Gets the <see cref="PacketBufferPool"/> backing packet buffers produced by this transport.
    /// </summary>
    PacketBufferPool BufferPool { get; }

    /// <summary>
    /// Attempts to dequeue the next pending transport event without blocking or allocating.
    /// </summary>
    /// <param name="transportEvent">When this method returns, contains the dequeued event if available; otherwise, default.</param>
    /// <returns><see langword="true"/> if an event was dequeued; otherwise, <see langword="false"/>.</returns>
    bool TryPollEvent(out NetTransportEvent transportEvent);

    /// <summary>
    /// Attempts to enqueue a serialized packet payload for delivery to <paramref name="connectionId"/> without blocking or allocating.
    /// </summary>
    /// <param name="connectionId">The target peer connection identifier.</param>
    /// <param name="channel">The delivery channel class.</param>
    /// <param name="payload">The serialized packet bytes.</param>
    /// <returns><see langword="true"/> if the packet was accepted by the transport; otherwise, <see langword="false"/>.</returns>
    bool TrySend(NetConnectionId connectionId, NetChannelKind channel, ReadOnlySpan<byte> payload);

    /// <summary>
    /// Disconnects the specified peer connection.
    /// </summary>
    /// <param name="connectionId">The peer connection identifier to disconnect.</param>
    void Disconnect(NetConnectionId connectionId);
}
