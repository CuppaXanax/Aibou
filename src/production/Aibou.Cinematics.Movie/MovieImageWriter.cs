using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Aibou.Cinematics.Movie;

/// <summary>Encodes rendered linear-light image data as PNG or OpenEXR.</summary>
public static class MovieImageWriter
{
    /// <summary>
    /// Writes a PNG from linear-light, straight-alpha RGBA float pixels.
    /// The span must contain at least <c>width * height * 4</c> values.
    /// </summary>
    public static void WritePng(Stream destination, ReadOnlySpan<float> rgba, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (!destination.CanWrite)
        {
            throw new ArgumentException("The destination stream must be writable.", nameof(destination));
        }

        int requiredValues = checked(width * height * 4);
        if (rgba.Length < requiredValues)
        {
            throw new ArgumentException($"The pixel buffer must contain at least {requiredValues} RGBA values.", nameof(rgba));
        }

        using var raw = new MemoryStream(checked((width * 4 + 1) * height));
        byte[] row = new byte[checked(width * 4 + 1)];
        for (int y = 0; y < height; y++)
        {
            row[0] = 0;
            int rowOffset = y * width * 4;
            for (int x = 0; x < width; x++)
            {
                int p = x * 4;
                row[1 + p] = ToByte(ToSrgb(rgba[rowOffset + p]));
                row[2 + p] = ToByte(ToSrgb(rgba[rowOffset + p + 1]));
                row[3 + p] = ToByte(ToSrgb(rgba[rowOffset + p + 2]));
                row[4 + p] = ToByte(rgba[rowOffset + p + 3]);
            }

            raw.Write(row);
        }

        raw.Position = 0;
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            raw.CopyTo(zlib);
        }

        destination.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 8;
        header[9] = 6;
        header[10] = 0;
        header[11] = 0;
        header[12] = 0;
        WriteChunk(destination, "IHDR"u8, header);
        WriteChunk(destination, "sRGB"u8, new byte[] { 0 });
        Span<byte> gamma = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(gamma, 45455);
        WriteChunk(destination, "gAMA"u8, gamma);
        WriteChunk(destination, "IDAT"u8, compressed.GetBuffer().AsSpan(0, checked((int)compressed.Length)));
        WriteChunk(destination, "IEND"u8, ReadOnlySpan<byte>.Empty);
    }

    internal static void WriteExrHalf(Stream destination, ReadOnlySpan<float> rgba, int width, int height)
    {
        using var header = new MemoryStream();
        using (var writer = new BinaryWriter(header, Encoding.ASCII, leaveOpen: true))
        {
            writer.Write(20000630);
            writer.Write(2);
            WriteAttribute(writer, "channels", "chlist", BuildChannels());
            WriteAttribute(writer, "compression", "compression", new byte[] { 0 });
            WriteAttribute(writer, "chromaticities", "chromaticities", BuildChromaticities());
            WriteAttribute(writer, "dataWindow", "box2i", BuildBox(width, height));
            WriteAttribute(writer, "displayWindow", "box2i", BuildBox(width, height));
            WriteAttribute(writer, "lineOrder", "lineOrder", new byte[] { 0 });
            WriteAttribute(writer, "pixelAspectRatio", "float", BitConverter.GetBytes(1.0f));
            WriteAttribute(writer, "screenWindowCenter", "v2f", new byte[8]);
            WriteAttribute(writer, "screenWindowWidth", "float", BitConverter.GetBytes(1.0f));
            writer.Write((byte)0);
            long firstChunk = header.Position + (long)height * sizeof(long);
            long chunkSize = sizeof(int) * 2L + width * 8L;
            for (int y = 0; y < height; y++)
            {
                writer.Write(firstChunk + (chunkSize * y));
            }

            for (int y = 0; y < height; y++)
            {
                writer.Write(y);
                writer.Write(checked(width * 8));
                for (int channel = 2; channel >= 0; channel--)
                {
                    WriteChannel(writer, rgba, width, y, channel);
                }

                WriteChannel(writer, rgba, width, y, 3);
            }
        }

        header.Position = 0;
        header.CopyTo(destination);
    }

    private static void WriteChannel(BinaryWriter writer, ReadOnlySpan<float> rgba, int width, int y, int channel)
    {
        int offset = y * width * 4 + channel;
        for (int x = 0; x < width; x++, offset += 4)
        {
            writer.Write(BitConverter.HalfToUInt16Bits((Half)rgba[offset]));
        }
    }

    private static byte[] BuildChannels()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        foreach (string channel in new[] { "B", "G", "R", "A" })
        {
            WriteCString(writer, channel);
            writer.Write(1);
            writer.Write((byte)0);
            writer.Write(new byte[3]);
            writer.Write(1);
            writer.Write(1);
        }

        writer.Write((byte)0);
        return stream.ToArray();
    }

    private static byte[] BuildBox(int width, int height)
    {
        byte[] box = new byte[16];
        BinaryPrimitives.WriteInt32LittleEndian(box, 0);
        BinaryPrimitives.WriteInt32LittleEndian(box.AsSpan(4), 0);
        BinaryPrimitives.WriteInt32LittleEndian(box.AsSpan(8), width - 1);
        BinaryPrimitives.WriteInt32LittleEndian(box.AsSpan(12), height - 1);
        return box;
    }

    private static byte[] BuildChromaticities()
    {
        using var stream = new MemoryStream(8 * sizeof(float));
        using var writer = new BinaryWriter(stream);
        writer.Write(0.64f);
        writer.Write(0.33f);
        writer.Write(0.30f);
        writer.Write(0.60f);
        writer.Write(0.15f);
        writer.Write(0.06f);
        writer.Write(0.3127f);
        writer.Write(0.3290f);
        return stream.ToArray();
    }

    private static void WriteAttribute(BinaryWriter writer, string name, string type, byte[] value)
    {
        WriteCString(writer, name);
        WriteCString(writer, type);
        writer.Write(value.Length);
        writer.Write(value);
    }

    private static void WriteCString(BinaryWriter writer, string value)
    {
        writer.Write(Encoding.ASCII.GetBytes(value));
        writer.Write((byte)0);
    }

    private static float ToSrgb(float value)
    {
        value = Math.Clamp(float.IsFinite(value) ? value : 0, 0, 1);
        return value <= 0.0031308f ? value * 12.92f : (1.055f * MathF.Pow(value, 1 / 2.4f)) - 0.055f;
    }

    private static byte ToByte(float value) => (byte)Math.Clamp((int)MathF.Round(Math.Clamp(float.IsFinite(value) ? value : 0, 0, 1) * 255), 0, 255);

    private static void WriteChunk(Stream stream, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> intBuffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(intBuffer, data.Length);
        stream.Write(intBuffer);
        stream.Write(type);
        stream.Write(data);
        uint crc = Crc32(type, data);
        BinaryPrimitives.WriteUInt32BigEndian(intBuffer, crc);
        stream.Write(intBuffer);
    }

    private static uint Crc32(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second)
    {
        uint crc = 0xffffffff;
        foreach (byte value in first)
        {
            crc = (crc >> 8) ^ CrcTable[(crc ^ value) & 0xff];
        }

        foreach (byte value in second)
        {
            crc = (crc >> 8) ^ CrcTable[(crc ^ value) & 0xff];
        }

        return ~crc;
    }

    private static uint[] CreateCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < table.Length; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xedb88320 ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }

    private static readonly uint[] CrcTable = CreateCrcTable();
}
