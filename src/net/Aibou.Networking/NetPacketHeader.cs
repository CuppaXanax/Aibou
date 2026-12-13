namespace Aibou.Networking;

/// <summary>
/// Represents the fixed-size wire header prefixed to every replication packet, carrying the schema protocol hash, sequence number, redundant 32-bit acknowledgment bitfield, simulation tick, and channel flags.
/// </summary>
public readonly struct NetPacketHeader : IEquatable<NetPacketHeader>
{
    /// <summary>
    /// The encoded header size in bits (136 bits / 17 bytes).
    /// </summary>
    public const int HeaderBitSize = 32 + 16 + 16 + 32 + 32 + 8;

    /// <summary>
    /// The encoded header size in bytes (17 bytes).
    /// </summary>
    public const int HeaderByteSize = HeaderBitSize / 8;

    /// <summary>
    /// Initializes a new instance of the <see cref="NetPacketHeader"/> struct.
    /// </summary>
    /// <param name="protocolHash">The deterministic schema protocol hash.</param>
    /// <param name="sequence">The sender's 16-bit wrapping packet sequence number.</param>
    /// <param name="ack">The latest remote packet sequence number received by the sender.</param>
    /// <param name="ackBits">A 32-bit bitfield acknowledging the 32 sequence numbers preceding <paramref name="ack"/>.</param>
    /// <param name="tick">The authoritative simulation tick associated with this packet.</param>
    /// <param name="flags">Channel and stream flags.</param>
    public NetPacketHeader(uint protocolHash, ushort sequence, ushort ack, uint ackBits, uint tick, byte flags)
    {
        ProtocolHash = protocolHash;
        Sequence = sequence;
        Ack = ack;
        AckBits = ackBits;
        Tick = tick;
        Flags = flags;
    }

    /// <summary>
    /// Gets the deterministic schema protocol hash used to reject incompatible or corrupt packets.
    /// </summary>
    public uint ProtocolHash { get; }

    /// <summary>
    /// Gets the sender's 16-bit wrapping packet sequence number.
    /// </summary>
    public ushort Sequence { get; }

    /// <summary>
    /// Gets the latest remote packet sequence number acknowledged by the sender.
    /// </summary>
    public ushort Ack { get; }

    /// <summary>
    /// Gets the 32-bit acknowledgment bitfield where bit <c>i</c> (0..31) indicates receipt of <c>Ack - 1 - i</c>.
    /// </summary>
    public uint AckBits { get; }

    /// <summary>
    /// Gets the simulation tick associated with this packet.
    /// </summary>
    public uint Tick { get; }

    /// <summary>
    /// Gets the channel and stream flags for this packet.
    /// </summary>
    public byte Flags { get; }

    /// <summary>
    /// Writes this packet header to the specified <see cref="NetBitWriter"/>.
    /// </summary>
    /// <param name="writer">The destination bit writer.</param>
    public void Write(ref NetBitWriter writer)
    {
        writer.WriteUInt32(ProtocolHash);
        writer.WriteUInt16(Sequence);
        writer.WriteUInt16(Ack);
        writer.WriteUInt32(AckBits);
        writer.WriteUInt32(Tick);
        writer.WriteByte(Flags);
    }

    /// <summary>
    /// Attempts to read a <see cref="NetPacketHeader"/> from the specified <see cref="NetBitReader"/> without throwing.
    /// </summary>
    /// <param name="reader">The source bit reader.</param>
    /// <param name="header">When this method returns, contains the decoded header if successful; otherwise, default.</param>
    /// <returns><see langword="true"/> if the header was completely decoded; otherwise, <see langword="false"/>.</returns>
    public static bool TryRead(ref NetBitReader reader, out NetPacketHeader header)
    {
        if (!reader.TryReadUInt32(out uint protocolHash) ||
            !reader.TryReadUInt16(out ushort sequence) ||
            !reader.TryReadUInt16(out ushort ack) ||
            !reader.TryReadUInt32(out uint ackBits) ||
            !reader.TryReadUInt32(out uint tick) ||
            !reader.TryReadByte(out byte flags))
        {
            header = default;
            return false;
        }

        header = new NetPacketHeader(protocolHash, sequence, ack, ackBits, tick, flags);
        return true;
    }

    /// <inheritdoc />
    public bool Equals(NetPacketHeader other) =>
        ProtocolHash == other.ProtocolHash &&
        Sequence == other.Sequence &&
        Ack == other.Ack &&
        AckBits == other.AckBits &&
        Tick == other.Tick &&
        Flags == other.Flags;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is NetPacketHeader other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(ProtocolHash, Sequence, Ack, AckBits, Tick, Flags);

    /// <summary>
    /// Determines whether two <see cref="NetPacketHeader"/> instances are equal.
    /// </summary>
    public static bool operator ==(NetPacketHeader left, NetPacketHeader right) => left.Equals(right);

    /// <summary>
    /// Determines whether two <see cref="NetPacketHeader"/> instances are not equal.
    /// </summary>
    public static bool operator !=(NetPacketHeader left, NetPacketHeader right) => !left.Equals(right);
}
