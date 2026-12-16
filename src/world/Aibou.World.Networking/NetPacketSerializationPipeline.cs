using System.Buffers.Binary;
using System.IO.Compression;

namespace Aibou.World.Networking;

/// <summary>
/// Optional packet-boundary compression and diagnostics for replication serialization.
/// A null pipeline preserves the original packet bytes and allocation profile.
/// </summary>
/// <remarks>Use one instance per replication manager. Enable compression on both peers before sending compressed frames.</remarks>
public sealed class NetPacketSerializationPipeline
{
    private const int EnvelopeSize = sizeof(uint) + sizeof(ushort);
    private const int MaxPacketLength = Aibou.Networking.PacketBufferPool.SafePayloadBudget;

    private byte[]? _compressionBuffer;
    private byte[]? _decompressionBuffer;
    private long _packetsSent;
    private long _packetsReceived;
    private long _compressedPackets;
    private long _decompressionFailures;
    private long _plainBytesSent;
    private long _wireBytesSent;
    private long _wireBytesReceived;
    private long _plainBytesReceived;

    /// <summary>Initializes an optional serialization pipeline.</summary>
    /// <param name="enableCompression">Compress packets only when the framed result is smaller.</param>
    /// <param name="enableDiagnostics">Collect packet and byte counters.</param>
    public NetPacketSerializationPipeline(bool enableCompression = true, bool enableDiagnostics = true)
    {
        EnableCompression = enableCompression;
        EnableDiagnostics = enableDiagnostics;
    }

    /// <summary>Gets whether Brotli compression is enabled for packets that compress smaller.</summary>
    public bool EnableCompression { get; }

    /// <summary>Gets whether serialization counters are collected.</summary>
    public bool EnableDiagnostics { get; }

    /// <summary>Gets successfully sent packets through this pipeline.</summary>
    public long PacketsSent => _packetsSent;

    /// <summary>Gets successfully received packets through this pipeline.</summary>
    public long PacketsReceived => _packetsReceived;

    /// <summary>Gets sent packets that were compressed.</summary>
    public long CompressedPackets => _compressedPackets;

    /// <summary>Gets compressed frames rejected during decompression.</summary>
    public long DecompressionFailures => _decompressionFailures;

    /// <summary>Gets uncompressed bytes for successful sends.</summary>
    public long PlainBytesSent => _plainBytesSent;

    /// <summary>Gets bytes placed on the transport for successful sends.</summary>
    public long WireBytesSent => _wireBytesSent;

    /// <summary>Gets bytes received from the transport.</summary>
    public long WireBytesReceived => _wireBytesReceived;

    /// <summary>Gets bytes after successful receive decompression.</summary>
    public long PlainBytesReceived => _plainBytesReceived;

    internal ReadOnlySpan<byte> Encode(ReadOnlySpan<byte> packet, uint protocolHash, out bool compressed)
    {
        compressed = false;
        if (!EnableCompression || packet.Length <= EnvelopeSize + 8 || packet.Length > MaxPacketLength)
        {
            return packet;
        }

        _compressionBuffer ??= new byte[MaxPacketLength + 512];
        Span<byte> destination = _compressionBuffer;
        if (!BrotliEncoder.TryCompress(packet, destination.Slice(EnvelopeSize), out int compressedLength, quality: 1, window: 10) ||
            compressedLength + EnvelopeSize >= packet.Length ||
            compressedLength + EnvelopeSize > Aibou.Networking.PacketBufferPool.SafePayloadBudget)
        {
            return packet;
        }

        // Plain packets begin with the schema hash, so no fixed magic is reserved.
        BinaryPrimitives.WriteUInt32LittleEndian(destination, ~protocolHash);
        BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(sizeof(uint)), checked((ushort)packet.Length));
        compressed = true;
        return destination.Slice(0, EnvelopeSize + compressedLength);
    }

    internal bool TryDecode(ReadOnlySpan<byte> wirePacket, uint protocolHash, out ReadOnlySpan<byte> packet)
    {
        packet = wirePacket;
        if (EnableCompression && wirePacket.Length > EnvelopeSize &&
            BinaryPrimitives.ReadUInt32LittleEndian(wirePacket) == ~protocolHash)
        {
            int plainLength = BinaryPrimitives.ReadUInt16LittleEndian(wirePacket.Slice(sizeof(uint)));
            if (plainLength <= 0 || plainLength > MaxPacketLength)
            {
                RecordDecodeFailure(wirePacket.Length);
                return false;
            }

            _decompressionBuffer ??= new byte[MaxPacketLength];
            if (!BrotliDecoder.TryDecompress(
                    wirePacket.Slice(EnvelopeSize),
                    _decompressionBuffer.AsSpan(0, plainLength),
                    out int bytesWritten) ||
                bytesWritten != plainLength)
            {
                RecordDecodeFailure(wirePacket.Length);
                return false;
            }

            packet = _decompressionBuffer.AsSpan(0, plainLength);
        }

        if (EnableDiagnostics)
        {
            _packetsReceived++;
            _wireBytesReceived += wirePacket.Length;
            _plainBytesReceived += packet.Length;
        }

        return true;
    }

    internal void RecordSent(int plainLength, int wireLength, bool compressed)
    {
        if (!EnableDiagnostics)
        {
            return;
        }

        _packetsSent++;
        _plainBytesSent += plainLength;
        _wireBytesSent += wireLength;
        if (compressed)
        {
            _compressedPackets++;
        }
    }

    private void RecordDecodeFailure(int wireLength)
    {
        if (!EnableDiagnostics)
        {
            return;
        }

        _decompressionFailures++;
        _wireBytesReceived += wireLength;
    }
}
