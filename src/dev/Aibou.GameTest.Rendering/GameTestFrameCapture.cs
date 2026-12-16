using System.Buffers.Binary;
using System.IO.Compression;

namespace Aibou.GameTest.Rendering;

/// <summary>
/// Represents an immutable RGBA8 frame captured from an <see cref="Aibou.Rhi.IRhiDevice"/> backbuffer or render texture,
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
