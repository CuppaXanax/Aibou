using System.Buffers.Binary;
using System.IO.Compression;

namespace Aibou.Rendering;

/// <summary>Writes RGBA8 pixels as PNG for diagnostic captures.</summary>
internal static class PngEncoder
{
    internal static readonly byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];
    private const int ImageHeaderBytes = 13;
    private const int Crc32TableEntries = 256;
    private static readonly uint[] Crc32Table = BuildCrc32Table();

    internal static void WriteRgba(Stream stream, uint width, uint height, ReadOnlySpan<byte> rgba, bool forceOpaqueAlpha)
    {
        stream.Write(Signature);

        Span<byte> ihdr = stackalloc byte[ImageHeaderBytes];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr[0..4], width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8; // 8-bit depth
        ihdr[9] = 6; // RGBA color type
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(stream, "IHDR"u8, ihdr);

        int rowBytes = checked((int)(width * 4u));
        byte[] rawRow = new byte[rowBytes];
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            for (int y = 0; y < (int)height; y++)
            {
                zlib.WriteByte(0); // Filter type 0 (None)
                ReadOnlySpan<byte> srcRow = rgba.Slice(y * rowBytes, rowBytes);
                if (forceOpaqueAlpha)
                {
                    srcRow.CopyTo(rawRow);
                    for (int x = 3; x < rowBytes; x += 4)
                    {
                        rawRow[x] = 255;
                    }

                    zlib.Write(rawRow, 0, rowBytes);
                }
                else
                {
                    zlib.Write(srcRow);
                }
            }
        }

        WriteChunk(stream, "IDAT"u8, compressed.ToArray());
        WriteChunk(stream, "IEND"u8, ReadOnlySpan<byte>.Empty);
    }

    private static void WriteChunk(Stream stream, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> header = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32BigEndian(header, (uint)data.Length);
        stream.Write(header);
        stream.Write(type);
        if (!data.IsEmpty)
        {
            stream.Write(data);
        }

        uint crc = 0xFFFFFFFFu;
        crc = UpdateCrc(crc, type);
        crc = UpdateCrc(crc, data);
        BinaryPrimitives.WriteUInt32BigEndian(header, ~crc);
        stream.Write(header);
    }

    internal static uint UpdateCrc(uint crc, ReadOnlySpan<byte> bytes)
    {
        for (int i = 0; i < bytes.Length; i++)
        {
            crc = Crc32Table[(crc ^ bytes[i]) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    private static uint[] BuildCrc32Table()
    {
        uint[] table = new uint[Crc32TableEntries];
        for (uint n = 0; n < Crc32TableEntries; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1u) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }
        return table;
    }
}
