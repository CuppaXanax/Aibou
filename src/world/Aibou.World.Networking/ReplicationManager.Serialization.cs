using Aibou.Networking;

namespace Aibou.World.Networking;

public sealed partial class ReplicationManager
{
    /// <summary>Gets or sets the optional compression and diagnostics pipeline applied at packet serialization boundaries.</summary>
    /// <remarks>A null value preserves the existing packet format and avoids pipeline scratch allocations.</remarks>
    public NetPacketSerializationPipeline? PacketSerializationPipeline { get; set; }

    private bool TrySendSerializedPacket(
        INetTransport transport,
        NetConnectionId connectionId,
        NetChannelKind channel,
        ReadOnlySpan<byte> packet,
        out int wireLength)
    {
        NetPacketSerializationPipeline? pipeline = PacketSerializationPipeline;
        if (pipeline is null)
        {
            wireLength = packet.Length;
            return transport.TrySend(connectionId, channel, packet);
        }

        ReadOnlySpan<byte> wirePacket = pipeline.Encode(packet, Registry.ProtocolHash, out bool compressed);
        wireLength = wirePacket.Length;
        bool sent = transport.TrySend(connectionId, channel, wirePacket);
        if (sent)
        {
            pipeline.RecordSent(packet.Length, wireLength, compressed);
        }

        return sent;
    }
}
