using System.Buffers.Binary;
using System.Text;
using Aibou.Core.Reload;

namespace Aibou.Development;

/// <summary>
/// Implements the AOT-safe binary wire framing used to push hot-reloaded asset payloads over WebSockets
/// from a development host to remote devices and browser clients.
/// Frame layout (little-endian):
/// <c>[byte AssetKind][int32 uriUtf8ByteLen][utf8 uri bytes][int32 payloadByteLen][raw asset bytes]</c>.
/// </summary>
public static class RemoteAssetRelayProtocol
{
    private const int HeaderPrefixSize = sizeof(byte) + sizeof(int);
    private const int FixedFramingOverhead = sizeof(byte) + sizeof(int) + sizeof(int);

    /// <summary>
    /// Maximum permitted UTF-8 byte length for a logical asset URI in a relay frame.
    /// </summary>
    public const int MaxUriByteLength = 4096;

    /// <summary>
    /// Maximum permitted raw asset payload byte length in a relay frame (64 MiB).
    /// </summary>
    public const int MaxPayloadByteLength = 64 * 1024 * 1024;

    /// <summary>
    /// Encodes an asset change notification and its raw bytes into a newly allocated binary relay frame.
    /// </summary>
    /// <param name="kind">The category of the changed asset.</param>
    /// <param name="uri">The normalized logical asset URI.</param>
    /// <param name="payload">The raw encoded asset bytes.</param>
    /// <returns>The encoded binary relay frame.</returns>
    public static byte[] Encode(AssetKind kind, string uri, ReadOnlySpan<byte> payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);

        int uriByteLength = Encoding.UTF8.GetByteCount(uri);
        if (uriByteLength > MaxUriByteLength)
        {
            throw new ArgumentOutOfRangeException(nameof(uri), $"URI UTF-8 byte length ({uriByteLength}) exceeds maximum ({MaxUriByteLength}).");
        }

        if (payload.Length > MaxPayloadByteLength)
        {
            throw new ArgumentOutOfRangeException(nameof(payload), $"Payload byte length ({payload.Length}) exceeds maximum ({MaxPayloadByteLength}).");
        }

        int totalLength = FixedFramingOverhead + uriByteLength + payload.Length;
        byte[] buffer = new byte[totalLength];
        _ = TryEncode(kind, uri, payload, buffer, out _);
        return buffer;
    }

    /// <summary>
    /// Attempts to encode an asset change notification and its raw bytes into <paramref name="destination"/>.
    /// </summary>
    /// <param name="kind">The category of the changed asset.</param>
    /// <param name="uri">The normalized logical asset URI.</param>
    /// <param name="payload">The raw encoded asset bytes.</param>
    /// <param name="destination">The destination buffer.</param>
    /// <param name="bytesWritten">Receives the total number of bytes written when successful.</param>
    /// <returns><see langword="true"/> if encoding succeeded; otherwise <see langword="false"/>.</returns>
    public static bool TryEncode(
        AssetKind kind,
        string uri,
        ReadOnlySpan<byte> payload,
        Span<byte> destination,
        out int bytesWritten)
    {
        bytesWritten = 0;
        if (string.IsNullOrWhiteSpace(uri))
        {
            return false;
        }

        int uriByteLength = Encoding.UTF8.GetByteCount(uri);
        if (uriByteLength <= 0 || uriByteLength > MaxUriByteLength || payload.Length > MaxPayloadByteLength)
        {
            return false;
        }

        int totalLength = FixedFramingOverhead + uriByteLength + payload.Length;
        if (destination.Length < totalLength)
        {
            return false;
        }

        destination[0] = (byte)kind;
        BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(1, sizeof(int)), uriByteLength);
        int encodedUriBytes = Encoding.UTF8.GetBytes(uri.AsSpan(), destination.Slice(HeaderPrefixSize, uriByteLength));
        int payloadLengthOffset = HeaderPrefixSize + encodedUriBytes;
        BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(payloadLengthOffset, sizeof(int)), payload.Length);
        payload.CopyTo(destination.Slice(payloadLengthOffset + sizeof(int), payload.Length));

        bytesWritten = totalLength;
        return true;
    }

    /// <summary>
    /// Attempts to decode a binary relay frame into its <see cref="AssetKind"/>, logical URI, and zero-copy payload slice.
    /// </summary>
    /// <param name="frame">The received binary frame.</param>
    /// <param name="kind">Receives the decoded asset kind.</param>
    /// <param name="uri">Receives the decoded UTF-8 asset URI.</param>
    /// <param name="payload">Receives a slice referencing the raw asset bytes within <paramref name="frame"/>.</param>
    /// <returns><see langword="true"/> if the frame is valid and was decoded; otherwise <see langword="false"/>.</returns>
    public static bool TryDecode(
        ReadOnlyMemory<byte> frame,
        out AssetKind kind,
        out string uri,
        out ReadOnlyMemory<byte> payload)
    {
        kind = AssetKind.None;
        uri = string.Empty;
        payload = ReadOnlyMemory<byte>.Empty;

        ReadOnlySpan<byte> span = frame.Span;
        if (span.Length < FixedFramingOverhead)
        {
            return false;
        }

        byte rawKind = span[0];
        if (rawKind > (byte)AssetKind.Code)
        {
            return false;
        }

        int uriByteLength = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(1, sizeof(int)));
        if (uriByteLength <= 0 || uriByteLength > MaxUriByteLength)
        {
            return false;
        }

        int payloadLengthOffset = HeaderPrefixSize + uriByteLength;
        if (payloadLengthOffset + sizeof(int) > span.Length)
        {
            return false;
        }

        int payloadByteLength = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(payloadLengthOffset, sizeof(int)));
        int payloadOffset = payloadLengthOffset + sizeof(int);
        if (payloadByteLength < 0 || payloadByteLength > MaxPayloadByteLength || payloadOffset + payloadByteLength > span.Length)
        {
            return false;
        }

        uri = Encoding.UTF8.GetString(span.Slice(HeaderPrefixSize, uriByteLength));
        kind = (AssetKind)rawKind;
        payload = frame.Slice(payloadOffset, payloadByteLength);
        return true;
    }
}
