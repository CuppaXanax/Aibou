using System.Buffers.Binary;
using Aibou.Content.Assets;

namespace Aibou.Content;

/// <summary>Reads the supported, un-supercompressed 2D KTX2 formats emitted by Aibou.Cooker.</summary>
public static class Ktx2TextureReader
{
    private static ReadOnlySpan<byte> Identifier =>
        [0xAB, 0x4B, 0x54, 0x58, 0x20, 0x32, 0x30, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Reads a cooked KTX2 image without decoding its texel or block payload.</summary>
    public static AibouTexture Read(ReadOnlySpan<byte> data, string name)
    {
        if (data.Length < 80 || !data[..12].SequenceEqual(Identifier))
        {
            throw new InvalidDataException($"Texture '{name}' is not a valid KTX2 file.");
        }

        ReadOnlySpan<byte> header = data[12..80];
        uint vkFormat = BinaryPrimitives.ReadUInt32LittleEndian(header);
        uint typeSize = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
        uint width = BinaryPrimitives.ReadUInt32LittleEndian(header[8..]);
        uint height = BinaryPrimitives.ReadUInt32LittleEndian(header[12..]);
        uint depth = BinaryPrimitives.ReadUInt32LittleEndian(header[16..]);
        uint layerCount = BinaryPrimitives.ReadUInt32LittleEndian(header[20..]);
        uint faceCount = BinaryPrimitives.ReadUInt32LittleEndian(header[24..]);
        uint levelCount = BinaryPrimitives.ReadUInt32LittleEndian(header[28..]);
        uint supercompression = BinaryPrimitives.ReadUInt32LittleEndian(header[32..]);
        uint dfdOffset = BinaryPrimitives.ReadUInt32LittleEndian(header[36..]);
        uint dfdLength = BinaryPrimitives.ReadUInt32LittleEndian(header[40..]);
        AibouTextureFormat format = vkFormat switch
        {
            37 => AibouTextureFormat.Rgba8Unorm,
            43 => AibouTextureFormat.Rgba8Srgb,
            139 => AibouTextureFormat.Bc4Unorm,
            141 => AibouTextureFormat.Bc5Unorm,
            145 => AibouTextureFormat.Bc7Unorm,
            146 => AibouTextureFormat.Bc7Srgb,
            _ => throw new InvalidDataException($"Texture '{name}' uses unsupported KTX2 Vulkan format {vkFormat}.")
        };

        if (typeSize != 1 || width == 0 || height == 0 || depth != 0 || layerCount != 0 ||
            faceCount != 1 || levelCount == 0 || levelCount > 32 || supercompression != 0)
        {
            throw new InvalidDataException($"Texture '{name}' has an unsupported KTX2 layout.");
        }

        ulong maxDimension = Math.Max(width, height);
        uint maxLevels = 1;
        while (maxDimension > 1)
        {
            maxDimension >>= 1;
            maxLevels++;
        }

        if (levelCount > maxLevels)
        {
            throw new InvalidDataException($"Texture '{name}' declares more mip levels than its dimensions permit.");
        }

        int levelIndexStart = 80;
        int levelIndexBytes = checked((int)levelCount * 24);
        int levelIndexEnd = checked(levelIndexStart + levelIndexBytes);
        if (levelIndexStart > data.Length - levelIndexBytes ||
            dfdOffset < levelIndexEnd || dfdLength < 28 || !ContainsRange(data.Length, dfdOffset, dfdLength))
        {
            throw new InvalidDataException($"Texture '{name}' contains a truncated KTX2 level index or data-format descriptor.");
        }

        ValidateDfd(data.Slice((int)dfdOffset, (int)dfdLength), format, name);
        var mips = new AibouTextureMip[levelCount];
        uint mipWidth = width;
        uint mipHeight = height;
        for (int i = 0; i < mips.Length; i++)
        {
            ReadOnlySpan<byte> entry = data.Slice(levelIndexStart + i * 24, 24);
            ulong offset = BinaryPrimitives.ReadUInt64LittleEndian(entry);
            ulong length = BinaryPrimitives.ReadUInt64LittleEndian(entry[8..]);
            ulong uncompressedLength = BinaryPrimitives.ReadUInt64LittleEndian(entry[16..]);
            ulong expectedLength = GetMipByteLength(format, mipWidth, mipHeight);
            bool overlapsDfd = offset < (ulong)dfdOffset + dfdLength && offset + length > dfdOffset;
            if ((offset & 7) != 0 || offset < (ulong)levelIndexEnd || overlapsDfd ||
                length != expectedLength || uncompressedLength != expectedLength ||
                offset > (ulong)data.Length || length > (ulong)data.Length - offset)
            {
                throw new InvalidDataException($"Texture '{name}' has an invalid or truncated KTX2 mip level {i}.");
            }

            mips[i] = new AibouTextureMip
            {
                Width = mipWidth,
                Height = mipHeight,
                Data = data.Slice((int)offset, (int)length).ToArray()
            };
            mipWidth = Math.Max(1, mipWidth / 2);
            mipHeight = Math.Max(1, mipHeight / 2);
        }

        return new AibouTexture
        {
            Name = name,
            Width = width,
            Height = height,
            Format = format,
            IsSrgb = format is AibouTextureFormat.Rgba8Srgb or AibouTextureFormat.Bc7Srgb,
            GenerateMips = false,
            MipLevels = mips
        };
    }

    private static ulong GetMipByteLength(AibouTextureFormat format, uint width, uint height)
    {
        if (format is AibouTextureFormat.Rgba8Unorm or AibouTextureFormat.Rgba8Srgb)
        {
            return checked((ulong)width * height * 4);
        }

        uint blockBytes = format == AibouTextureFormat.Bc4Unorm ? 8u : 16u;
        return checked((ulong)((width + 3) / 4) * ((height + 3) / 4) * blockBytes);
    }

    private static void ValidateDfd(ReadOnlySpan<byte> dfd, AibouTextureFormat format, string name)
    {
        int sampleCount = format switch
        {
            AibouTextureFormat.Rgba8Unorm or AibouTextureFormat.Rgba8Srgb => 4,
            AibouTextureFormat.Bc5Unorm => 2,
            _ => 1
        };
        uint expectedLength = checked((uint)(28 + sampleCount * 16));
        uint expectedModel = format switch
        {
            AibouTextureFormat.Rgba8Unorm or AibouTextureFormat.Rgba8Srgb => 1,
            AibouTextureFormat.Bc4Unorm => 131,
            AibouTextureFormat.Bc5Unorm => 132,
            _ => 134
        };
        bool srgb = format is AibouTextureFormat.Rgba8Srgb or AibouTextureFormat.Bc7Srgb;
        byte expectedTransfer = srgb ? (byte)2 : (byte)1;
        if (dfd.Length != expectedLength ||
            BinaryPrimitives.ReadUInt32LittleEndian(dfd) != expectedLength ||
            BinaryPrimitives.ReadUInt16LittleEndian(dfd[4..]) != 0 ||
            BinaryPrimitives.ReadUInt16LittleEndian(dfd[6..]) != 0 ||
            BinaryPrimitives.ReadUInt16LittleEndian(dfd[8..]) != 2 ||
            BinaryPrimitives.ReadUInt16LittleEndian(dfd[10..]) != expectedLength - 4 ||
            dfd[12] != expectedModel || dfd[14] != expectedTransfer)
        {
            throw new InvalidDataException($"Texture '{name}' has an invalid KTX2 data-format descriptor.");
        }

        int bytesPerBlock = format switch
        {
            AibouTextureFormat.Rgba8Unorm or AibouTextureFormat.Rgba8Srgb => 4,
            AibouTextureFormat.Bc4Unorm => 8,
            _ => 16
        };
        if (dfd[20] != bytesPerBlock ||
            dfd[16] != (format is AibouTextureFormat.Rgba8Unorm or AibouTextureFormat.Rgba8Srgb ? 0 : 3) ||
            dfd[17] != dfd[16])
        {
            throw new InvalidDataException($"Texture '{name}' has a KTX2 descriptor incompatible with its pixel format.");
        }
    }

    private static bool ContainsRange(int dataLength, uint offset, uint length) =>
        offset <= (uint)dataLength && length <= (uint)dataLength - offset;
}
