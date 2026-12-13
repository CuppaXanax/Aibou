namespace Aibou.Networking.Sharding;

/// <summary>
/// Wire message payload and allocation-free codec for the 3-phase fenced shard authority handoff (<c>Prepare</c> -&gt; <c>Accept</c> -&gt; <c>Commit</c> / <c>Abort</c>) and S2S border-band proxy replication.
/// </summary>
public readonly record struct ShardAuthorityTransfer(
    ShardTransferMessageKind Kind,
    NetEntityId NetId,
    ShardId SourceShard,
    ShardId TargetShard,
    uint Epoch,
    uint Tick,
    float X,
    float Y,
    float Z,
    float Vx,
    float Vy,
    float Vz,
    uint Sequence)
{
    private const uint WireMagic = 0x53485244u; // "SHRD"

    /// <summary>Maximum serialized wire size in bytes of a single transfer or proxy sync message.</summary>
    public const int MaxWireBytes = 64;

    /// <summary>
    /// Encodes this message into <paramref name="destination"/> and returns the byte length written.
    /// </summary>
    public int Write(Span<byte> destination)
    {
        var writer = new NetBitWriter(destination);
        writer.WriteUInt32(WireMagic);
        writer.WriteBits((ulong)Kind, 8);
        writer.WriteUInt32(NetId.RawValue);
        writer.WriteUInt16(SourceShard.Value);
        writer.WriteUInt16(TargetShard.Value);
        writer.WriteUInt32(Epoch);
        writer.WriteUInt32(Tick);
        writer.WriteUInt32(Sequence);

        bool hasState = Kind is ShardTransferMessageKind.Prepare or ShardTransferMessageKind.ProxySync;
        if (hasState)
        {
            writer.WriteUInt32(BitConverter.SingleToUInt32Bits(X));
            writer.WriteUInt32(BitConverter.SingleToUInt32Bits(Y));
            writer.WriteUInt32(BitConverter.SingleToUInt32Bits(Z));
            writer.WriteUInt32(BitConverter.SingleToUInt32Bits(Vx));
            writer.WriteUInt32(BitConverter.SingleToUInt32Bits(Vy));
            writer.WriteUInt32(BitConverter.SingleToUInt32Bits(Vz));
        }

        return writer.Flush();
    }

    /// <summary>
    /// Attempts to decode a wire message from <paramref name="payload"/> without throwing or allocating.
    /// </summary>
    public static bool TryRead(ReadOnlySpan<byte> payload, out ShardAuthorityTransfer message)
    {
        var reader = new NetBitReader(payload);
        if (!reader.TryReadUInt32(out uint magic) || magic != WireMagic ||
            !reader.TryReadBits(8, out ulong kindBits) ||
            !reader.TryReadUInt32(out uint rawNetId) ||
            !reader.TryReadUInt16(out ushort srcVal) ||
            !reader.TryReadUInt16(out ushort dstVal) ||
            !reader.TryReadUInt32(out uint epoch) ||
            !reader.TryReadUInt32(out uint tick) ||
            !reader.TryReadUInt32(out uint seq))
        {
            message = default;
            return false;
        }

        var kind = (ShardTransferMessageKind)kindBits;
        float x = 0f, y = 0f, z = 0f, vx = 0f, vy = 0f, vz = 0f;
        if (kind is ShardTransferMessageKind.Prepare or ShardTransferMessageKind.ProxySync)
        {
            if (!reader.TryReadUInt32(out uint bx) ||
                !reader.TryReadUInt32(out uint by) ||
                !reader.TryReadUInt32(out uint bz) ||
                !reader.TryReadUInt32(out uint bvx) ||
                !reader.TryReadUInt32(out uint bvy) ||
                !reader.TryReadUInt32(out uint bvz))
            {
                message = default;
                return false;
            }

            x = BitConverter.UInt32BitsToSingle(bx);
            y = BitConverter.UInt32BitsToSingle(by);
            z = BitConverter.UInt32BitsToSingle(bz);
            vx = BitConverter.UInt32BitsToSingle(bvx);
            vy = BitConverter.UInt32BitsToSingle(bvy);
            vz = BitConverter.UInt32BitsToSingle(bvz);
        }

        message = new ShardAuthorityTransfer(
            kind,
            NetEntityId.FromRawValue(rawNetId),
            new ShardId(srcVal),
            new ShardId(dstVal),
            epoch,
            tick,
            x,
            y,
            z,
            vx,
            vy,
            vz,
            seq);
        return !reader.HasError;
    }
}
