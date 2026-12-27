using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;

namespace Aibou.GameTest.Rendering;

/// <summary>
/// Represents an immutable RGBA8 frame captured from an <see cref="Aibou.RHI.IRHIDevice"/> backbuffer or render texture,
/// with zero-dependency PNG export and image-comparison metrics for CI and agentic visual verification.
/// </summary>
public sealed class GameTestFrameCapture
{
    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
    private static readonly uint[] Crc32Table = BuildCrc32Table();
    private readonly byte[] _rgba;

    /// <summary>
    /// Initializes a new <see cref="GameTestFrameCapture"/> wrapping a copy of <paramref name="rgbaPixels"/>.
    /// </summary>
    public GameTestFrameCapture(uint width, uint height, ReadOnlySpan<byte> rgbaPixels)
    {
        if (width == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Width must be greater than zero.");
        }

        if (height == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Height must be greater than zero.");
        }

        int expectedBytes = checked((int)(width * height * 4u));
        if (rgbaPixels.Length < expectedBytes)
        {
            throw new ArgumentException($"Expected at least {expectedBytes} RGBA8 bytes, got {rgbaPixels.Length}.", nameof(rgbaPixels));
        }

        Width = width;
        Height = height;
        _rgba = rgbaPixels[..expectedBytes].ToArray();
    }

    /// <summary>Gets the captured image width in pixels.</summary>
    public uint Width { get; }

    /// <summary>Gets the captured image height in pixels.</summary>
    public uint Height { get; }

    /// <summary>Gets a read-only view of the tightly packed RGBA8 pixel data.</summary>
    public ReadOnlySpan<byte> RgbaPixels => _rgba;

    /// <summary>
    /// Counts distinct 24-bit RGB colors sampled across the image (useful for detecting blank/solid-clear frames).
    /// </summary>
    /// <param name="stridePixels">Sampling step in pixels (1 = every pixel, 4 = every 4th pixel).</param>
    public int CountDistinctRgbColors(int stridePixels = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(stridePixels, 1);
        var seen = new HashSet<int>();
        int pixelCount = checked((int)(Width * Height));
        for (int p = 0; p < pixelCount; p += stridePixels)
        {
            int o = p * 4;
            int rgb = (_rgba[o] << 16) | (_rgba[o + 1] << 8) | _rgba[o + 2];
            seen.Add(rgb);
        }
        return seen.Count;
    }

    /// <summary>
    /// Computes the mean per-channel RGB difference in [0..255] between this capture and <paramref name="other"/>.
    /// </summary>
    public float MeanRgbDifference(GameTestFrameCapture other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (Width != other.Width || Height != other.Height)
        {
            throw new ArgumentException($"Frame dimensions differ ({Width}x{Height} vs {other.Width}x{other.Height}).", nameof(other));
        }

        long totalDiff = 0;
        int pixelCount = checked((int)(Width * Height));
        byte[] otherBytes = other._rgba;
        for (int p = 0; p < pixelCount; p++)
        {
            int o = p * 4;
            totalDiff += Math.Abs(_rgba[o] - otherBytes[o]);
            totalDiff += Math.Abs(_rgba[o + 1] - otherBytes[o + 1]);
            totalDiff += Math.Abs(_rgba[o + 2] - otherBytes[o + 2]);
        }

        return (float)totalDiff / (pixelCount * 3f);
    }

    /// <summary>Encodes this capture as an opaque-alpha (or full RGBA) PNG to <paramref name="outputPath"/>.</summary>
    public void SavePng(string outputPath, bool forceOpaqueAlpha = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        string? dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using var fs = File.Create(outputPath);
        WritePng(fs, forceOpaqueAlpha);
    }

    /// <summary>Encodes this capture as a standards-compliant PNG into <paramref name="stream"/>.</summary>
    public void WritePng(Stream stream, bool forceOpaqueAlpha = true)
    {
        ArgumentNullException.ThrowIfNull(stream);
        EncodeRgbaPng(stream, Width, Height, _rgba, forceOpaqueAlpha);
    }

    /// <summary>Loads an 8-bit RGB or RGBA non-interlaced PNG, such as a committed golden image.</summary>
    /// <exception cref="InvalidDataException">The file is not a PNG of a supported format or is corrupt.</exception>
    public static GameTestFrameCapture LoadPng(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var stream = File.OpenRead(path);
        try
        {
            return ReadPng(stream);
        }
        catch (InvalidDataException e)
        {
            throw new InvalidDataException($"{path}: {e.Message}", e);
        }
    }

    /// <summary>Decodes an 8-bit RGB or RGBA non-interlaced PNG from <paramref name="stream"/>.</summary>
    /// <exception cref="InvalidDataException">The data is not a PNG of a supported format or is corrupt.</exception>
    public static GameTestFrameCapture ReadPng(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        Span<byte> signature = stackalloc byte[8];
        stream.ReadExactly(signature);
        if (!signature.SequenceEqual(PngSignature))
        {
            throw new InvalidDataException("Not a PNG file.");
        }

        uint width = 0, height = 0;
        int channels = 0;
        using var idat = new MemoryStream();
        Span<byte> header = stackalloc byte[8];
        Span<byte> crcBytes = stackalloc byte[4];
        while (true)
        {
            stream.ReadExactly(header);
            int length = checked((int)BinaryPrimitives.ReadUInt32BigEndian(header[..4]));
            ReadOnlySpan<byte> type = header[4..8];
            byte[] data = new byte[length];
            stream.ReadExactly(data);
            stream.ReadExactly(crcBytes);
            uint crc = ~UpdateCrc(UpdateCrc(0xFFFFFFFFu, type), data);
            if (crc != BinaryPrimitives.ReadUInt32BigEndian(crcBytes))
            {
                throw new InvalidDataException($"PNG chunk {System.Text.Encoding.ASCII.GetString(type)} has a bad CRC.");
            }

            if (type.SequenceEqual("IHDR"u8))
            {
                if (length != 13)
                {
                    throw new InvalidDataException("PNG IHDR chunk is malformed.");
                }

                width = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(0, 4));
                height = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4, 4));
                channels = data[9] switch { 2 => 3, 6 => 4, _ => 0 };
                if (data[8] != 8 || channels == 0 || data[10] != 0 || data[11] != 0 || data[12] != 0)
                {
                    throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture,
                        $"Unsupported PNG format (bit depth {data[8]}, color type {data[9]}, interlace {data[12]}); expected 8-bit RGB or RGBA without interlacing."));
                }
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                idat.Write(data);
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                break;
            }
        }

        if (width == 0 || height == 0)
        {
            throw new InvalidDataException("PNG has no IHDR chunk or a zero dimension.");
        }

        int stride = checked((int)width * channels);
        byte[] raw = new byte[checked((stride + 1) * (int)height)];
        idat.Position = 0;
        using (var zlib = new ZLibStream(idat, CompressionMode.Decompress, leaveOpen: true))
        {
            try
            {
                zlib.ReadExactly(raw);
            }
            catch (EndOfStreamException e)
            {
                throw new InvalidDataException("PNG image data is truncated.", e);
            }
        }

        byte[] rgba = new byte[checked((int)(width * height * 4u))];
        byte[] previous = new byte[stride];
        byte[] current = new byte[stride];
        for (int y = 0; y < (int)height; y++)
        {
            int rowStart = y * (stride + 1);
            byte filter = raw[rowStart];
            raw.AsSpan(rowStart + 1, stride).CopyTo(current);
            Unfilter(filter, current, previous, channels);
            for (int x = 0; x < (int)width; x++)
            {
                int s = x * channels;
                int d = (y * (int)width + x) * 4;
                rgba[d] = current[s];
                rgba[d + 1] = current[s + 1];
                rgba[d + 2] = current[s + 2];
                rgba[d + 3] = channels == 4 ? current[s + 3] : (byte)255;
            }

            (previous, current) = (current, previous);
        }

        return new GameTestFrameCapture(width, height, rgba);
    }

    private static void Unfilter(byte filter, Span<byte> row, ReadOnlySpan<byte> previous, int bpp)
    {
        for (int i = 0; i < row.Length; i++)
        {
            int left = i >= bpp ? row[i - bpp] : 0;
            int up = previous[i];
            int upLeft = i >= bpp ? previous[i - bpp] : 0;
            int predictor = filter switch
            {
                0 => 0,
                1 => left,
                2 => up,
                3 => (left + up) >> 1,
                4 => Paeth(left, up, upLeft),
                _ => throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"Unknown PNG filter type {filter}."))
            };
            row[i] = (byte)(row[i] + predictor);
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    internal static void EncodeRgbaPng(Stream stream, uint width, uint height, ReadOnlySpan<byte> rgba, bool forceOpaqueAlpha)
    {
        stream.Write(PngSignature);

        Span<byte> ihdr = stackalloc byte[13];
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
        Span<byte> header = stackalloc byte[4];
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

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> bytes)
    {
        for (int i = 0; i < bytes.Length; i++)
        {
            crc = Crc32Table[(crc ^ bytes[i]) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    private static uint[] BuildCrc32Table()
    {
        uint[] table = new uint[256];
        for (uint n = 0; n < 256; n++)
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
