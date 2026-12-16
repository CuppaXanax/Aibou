using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Aibou.Animation.MotionCapture;

/// <summary>Decodes VMC root and bone transforms from OSC messages and bundles.</summary>
public static class OscVmcDecoder
{
    private const int MaximumBundleDepth = 8;
    private const int MaximumPacketBytes = 65_507;
    private const int MaximumStringBytes = 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);
    private static ReadOnlySpan<byte> BundleHeader => "#bundle\0"u8;

    /// <summary>
    /// Decodes recognized VMC transform messages into caller-owned storage. A false result means the
    /// packet is malformed, unsupported, or the destination was too small; count is reset to zero.
    /// </summary>
    public static bool TryDecode(ReadOnlySpan<byte> packet, Span<VmcPoseSample> destination, out int count)
    {
        count = 0;
        if (packet.IsEmpty || packet.Length > MaximumPacketBytes ||
            !DecodePacket(packet, destination, ref count, 0, 0))
        {
            count = 0;
            return false;
        }

        return true;
    }

    private static bool DecodePacket(
        ReadOnlySpan<byte> packet,
        Span<VmcPoseSample> destination,
        ref int count,
        int depth,
        int packetOffset)
    {
        if (depth > MaximumBundleDepth)
        {
            return false;
        }

        if (packet.StartsWith(BundleHeader))
        {
            if (packet.Length < 16)
            {
                return false;
            }

            int bundleOffset = 16;
            while (bundleOffset < packet.Length)
            {
                if (packet.Length - bundleOffset < 4)
                {
                    return false;
                }

                int elementLength = BinaryPrimitives.ReadInt32BigEndian(packet.Slice(bundleOffset, 4));
                bundleOffset += 4;
                if (elementLength <= 0 || elementLength > packet.Length - bundleOffset)
                {
                    return false;
                }

                if (!DecodePacket(
                    packet.Slice(bundleOffset, elementLength),
                    destination,
                    ref count,
                    depth + 1,
                    checked(packetOffset + bundleOffset)))
                {
                    return false;
                }

                bundleOffset += elementLength;
            }

            return bundleOffset == packet.Length;
        }

        if (!TryReadString(packet, 0, out ReadOnlySpan<byte> address, out int offset) ||
            !TryReadString(packet, offset, out ReadOnlySpan<byte> tags, out offset))
        {
            return false;
        }

        bool root = address.SequenceEqual("/VMC/Ext/Root/Pos"u8);
        bool bone = address.SequenceEqual("/VMC/Ext/Bone/Pos"u8);
        bool blend = address.SequenceEqual("/VMC/Ext/Blend/Val"u8);
        if (!root && !bone && !blend)
        {
            return TrySkipArguments(packet, tags, offset, out int endOffset) && endOffset == packet.Length;
        }

        int nameOffset = offset;
        if (blend)
        {
            if (!tags.SequenceEqual(",sf"u8) ||
                !TryReadString(packet, offset, out ReadOnlySpan<byte> channelName, out offset) ||
                packet.Length - offset != 4 ||
                channelName.IsEmpty ||
                !IsValidUtf8(channelName))
            {
                return false;
            }

            float value = ReadFloat(packet.Slice(offset, 4));
            if (!float.IsFinite(value) || count == destination.Length)
            {
                return false;
            }

            destination[count++] = new VmcPoseSample(
                VmcPoseKind.Blend,
                checked(packetOffset + nameOffset),
                channelName.Length,
                Vector3.Zero,
                Quaternion.Identity,
                Vector3.One,
                Vector3.Zero,
                value);
            return true;
        }

        bool extendedRoot = root && tags.SequenceEqual(",sfffffffffffff"u8);
        if ((!extendedRoot && !tags.SequenceEqual(",sfffffff"u8)) ||
            !TryReadString(packet, offset, out ReadOnlySpan<byte> nameBytes, out offset))
        {
            return false;
        }

        int floatCount = extendedRoot ? 13 : 7;
        if (packet.Length - offset != floatCount * 4 || nameBytes.IsEmpty || !IsValidUtf8(nameBytes))
        {
            return false;
        }

        Vector3 position = new(
            ReadFloat(packet.Slice(offset, 4)),
            ReadFloat(packet.Slice(offset + 4, 4)),
            ReadFloat(packet.Slice(offset + 8, 4)));
        Quaternion rotation = new(
            ReadFloat(packet.Slice(offset + 12, 4)),
            ReadFloat(packet.Slice(offset + 16, 4)),
            ReadFloat(packet.Slice(offset + 20, 4)),
            ReadFloat(packet.Slice(offset + 24, 4)));
        Vector3 scale = extendedRoot
            ? new Vector3(
                ReadFloat(packet.Slice(offset + 28, 4)),
                ReadFloat(packet.Slice(offset + 32, 4)),
                ReadFloat(packet.Slice(offset + 36, 4)))
            : Vector3.One;
        Vector3 positionOffset = extendedRoot
            ? new Vector3(
                ReadFloat(packet.Slice(offset + 40, 4)),
                ReadFloat(packet.Slice(offset + 44, 4)),
                ReadFloat(packet.Slice(offset + 48, 4)))
            : Vector3.Zero;
        if (!IsFinite(position) || !IsFinite(rotation) ||
            !float.IsFinite(rotation.LengthSquared()) || rotation.LengthSquared() < 1e-12f ||
            !IsFinite(scale) || !IsFinite(positionOffset) || count == destination.Length)
        {
            return false;
        }

        destination[count++] = new VmcPoseSample(
            root ? VmcPoseKind.Root : VmcPoseKind.Bone,
            checked(packetOffset + nameOffset),
            nameBytes.Length,
            position,
            Quaternion.Normalize(rotation),
            scale,
            positionOffset,
            0f);
        return true;
    }

    private static bool TryReadString(ReadOnlySpan<byte> packet, int offset, out ReadOnlySpan<byte> value, out int nextOffset)
    {
        value = default;
        nextOffset = offset;
        if ((uint)offset >= (uint)packet.Length)
        {
            return false;
        }

        int terminator = packet.Slice(offset).IndexOf((byte)0);
        if (terminator < 0 || terminator > MaximumStringBytes)
        {
            return false;
        }

        int paddedLength = (terminator + 4) & ~3;
        if (paddedLength > packet.Length - offset)
        {
            return false;
        }

        value = packet.Slice(offset, terminator);
        for (int i = terminator; i < paddedLength; i++)
        {
            if (packet[offset + i] != 0)
            {
                return false;
            }
        }

        nextOffset = offset + paddedLength;
        return true;
    }

    private static bool TrySkipArguments(ReadOnlySpan<byte> packet, ReadOnlySpan<byte> tags, int offset, out int nextOffset)
    {
        nextOffset = offset;
        if (tags.IsEmpty || tags[0] != (byte)',')
        {
            return false;
        }

        for (int i = 1; i < tags.Length; i++)
        {
            int byteCount;
            switch (tags[i])
            {
                case (byte)'i':
                case (byte)'f':
                case (byte)'c':
                case (byte)'r':
                case (byte)'m':
                    byteCount = 4;
                    break;
                case (byte)'h':
                case (byte)'d':
                case (byte)'t':
                    byteCount = 8;
                    break;
                case (byte)'s':
                case (byte)'S':
                    if (!TryReadString(packet, offset, out _, out offset))
                    {
                        return false;
                    }

                    continue;
                case (byte)'b':
                    if (packet.Length - offset < 4)
                    {
                        return false;
                    }

                    int blobSize = BinaryPrimitives.ReadInt32BigEndian(packet.Slice(offset, 4));
                    if (blobSize < 0 || blobSize > packet.Length - offset - 4)
                    {
                        return false;
                    }

                    long paddedBlobSize = ((long)blobSize + 3) & ~3L;
                    if (paddedBlobSize > packet.Length - offset - 4)
                    {
                        return false;
                    }

                    byteCount = checked(4 + (int)paddedBlobSize);
                    break;
                case (byte)'T':
                case (byte)'F':
                case (byte)'N':
                case (byte)'I':
                    continue;
                default:
                    return false;
            }

            if (byteCount > packet.Length - offset)
            {
                return false;
            }

            offset += byteCount;
        }

        nextOffset = offset;
        return true;
    }

    private static bool IsValidUtf8(ReadOnlySpan<byte> bytes)
    {
        try
        {
            _ = StrictUtf8.GetCharCount(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static float ReadFloat(ReadOnlySpan<byte> bytes) =>
        BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32BigEndian(bytes));

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private static bool IsFinite(Quaternion value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z) && float.IsFinite(value.W);
}
