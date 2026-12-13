namespace Aibou.Networking;

/// <summary>
/// Represents a single event dequeued from an <see cref="INetTransport"/>.
/// When <see cref="Kind"/> is <see cref="NetTransportEventKind.Data"/>, the consumer owns <see cref="Packet"/> and must call <see cref="PacketBuffer.Release"/>.
/// </summary>
public readonly struct NetTransportEvent : IEquatable<NetTransportEvent>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NetTransportEvent"/> struct.
    /// </summary>
    /// <param name="kind">The event kind.</param>
    /// <param name="connectionId">The associated connection identifier.</param>
    /// <param name="channel">The delivery channel kind.</param>
    /// <param name="packet">The pooled packet buffer for <see cref="NetTransportEventKind.Data"/> events; otherwise default.</param>
    public NetTransportEvent(
        NetTransportEventKind kind,
        NetConnectionId connectionId,
        NetChannelKind channel = NetChannelKind.Unreliable,
        PacketBuffer packet = default)
    {
        Kind = kind;
        ConnectionId = connectionId;
        Channel = channel;
        Packet = packet;
    }

    /// <summary>
    /// Gets the event kind.
    /// </summary>
    public NetTransportEventKind Kind { get; }

    /// <summary>
    /// Gets the connection identifier associated with this event.
    /// </summary>
    public NetConnectionId ConnectionId { get; }

    /// <summary>
    /// Gets the channel on which this event arrived.
    /// </summary>
    public NetChannelKind Channel { get; }

    /// <summary>
    /// Gets the rented packet buffer when <see cref="Kind"/> is <see cref="NetTransportEventKind.Data"/>.
    /// </summary>
    public PacketBuffer Packet { get; }

    /// <inheritdoc />
    public bool Equals(NetTransportEvent other) =>
        Kind == other.Kind &&
        ConnectionId == other.ConnectionId &&
        Channel == other.Channel &&
        Packet == other.Packet;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is NetTransportEvent other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Kind, ConnectionId, Channel, Packet);

    /// <summary>
    /// Determines whether two <see cref="NetTransportEvent"/> instances are equal.
    /// </summary>
    public static bool operator ==(NetTransportEvent left, NetTransportEvent right) => left.Equals(right);

    /// <summary>
    /// Determines whether two <see cref="NetTransportEvent"/> instances are not equal.
    /// </summary>
    public static bool operator !=(NetTransportEvent left, NetTransportEvent right) => !left.Equals(right);
}
