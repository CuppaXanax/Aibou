using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Imports Radiance HDR and scanline OpenEXR environments and cooks them
/// deterministically. Files without chromaticity metadata are assumed to use
/// linear Rec.709; explicitly different primaries are rejected.
/// </summary>
public static class HdrEnvironmentCodec
{
    private const uint OpenExrMagic = 20000630;
    private const int CookedVersion = 1;
    private const int ChromaticityComponentCount = 8;
    private const float ChromaticityTolerance = 0.0001f;
    private static ReadOnlySpan<float> Rec709Chromaticities =>
        [0.64f, 0.33f, 0.30f, 0.60f, 0.15f, 0.06f, 0.3127f, 0.3290f];
    private static ReadOnlySpan<byte> CookedMagic => "AIBH"u8;

    /// <summary>Imports a Radiance RGBE or single-part scanline OpenEXR image.</summary>
    /// <exception cref="InvalidDataException">The input is malformed or uses an unsupported encoding.</exception>
    public static HdrEnvironment Import(ReadOnlySpan<byte> data)
    {
        try
        {
            if (data.StartsWith("#?RADIANCE"u8) || data.StartsWith("#?RGBE"u8))
            {
                return ImportRadiance(data);
            }

            if (data.Length >= sizeof(uint) && BinaryPrimitives.ReadUInt32LittleEndian(data) == OpenExrMagic)
            {
                return ImportOpenExr(data);
            }

            throw new InvalidDataException("Unrecognized HDR environment format; expected Radiance HDR or OpenEXR.");
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception exception) when (
            exception is EndOfStreamException or OverflowException or ArgumentException)
        {
            throw new InvalidDataException($"Malformed HDR environment: {exception.Message}", exception);
        }
    }

    /// <summary>
    /// Attempts to import a Radiance HDR or OpenEXR image. On failure, returns a
    /// human-readable format or unsupported-encoding diagnostic.
    /// </summary>
    public static bool TryImport(ReadOnlySpan<byte> data, out HdrEnvironment? environment, out string? diagnostic)
    {
        try
        {
            environment = Import(data);
            diagnostic = null;
            return true;
        }
        catch (Exception exception) when (
            exception is InvalidDataException or EndOfStreamException or OverflowException or ArgumentException)
        {
            environment = null;
            diagnostic = exception.Message;
            return false;
        }
    }

    /// <summary>Encodes an environment into the versioned deterministic cooked representation.</summary>
    public static byte[] Cook(HdrEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        int length = checked(16 + environment.Width * environment.Height * 3 * sizeof(float));
        byte[] result = new byte[length];
        CookedMagic.CopyTo(result);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4), CookedVersion);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8), environment.Width);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(12), environment.Height);

        Span<byte> payload = result.AsSpan(16);
        int offset = 0;
        foreach (Vector3 pixel in environment.Pixels.Span)
        {
            BinaryPrimitives.WriteInt32LittleEndian(payload[offset..], BitConverter.SingleToInt32Bits(pixel.X));
            BinaryPrimitives.WriteInt32LittleEndian(payload[(offset + 4)..], BitConverter.SingleToInt32Bits(pixel.Y));
            BinaryPrimitives.WriteInt32LittleEndian(payload[(offset + 8)..], BitConverter.SingleToInt32Bits(pixel.Z));
            offset += 12;
        }

        return result;
    }

    /// <summary>Loads the versioned deterministic cooked representation.</summary>
    /// <exception cref="InvalidDataException">The cooked data is malformed or has an unsupported version.</exception>
    public static HdrEnvironment LoadCooked(ReadOnlySpan<byte> data)
    {
        if (data.Length < 16 || !data[..4].SequenceEqual(CookedMagic))
        {
            throw new InvalidDataException("Invalid cooked HDR environment header.");
        }

        int version = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
        if (version != CookedVersion)
        {
            throw new InvalidDataException($"Unsupported cooked HDR environment version {version}.");
        }

        int width = BinaryPrimitives.ReadInt32LittleEndian(data[8..]);
        int height = BinaryPrimitives.ReadInt32LittleEndian(data[12..]);
        int expectedLength;
        try
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
            expectedLength = checked(16 + width * height * 3 * sizeof(float));
        }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or OverflowException)
        {
            throw new InvalidDataException("Invalid cooked HDR environment dimensions.", exception);
        }

        if (data.Length != expectedLength)
        {
            throw new InvalidDataException("Cooked HDR environment pixel data has an invalid length.");
        }

        var pixels = new Vector3[checked(width * height)];
        int offset = 16;
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i] = new Vector3(
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data[offset..])),
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data[(offset + 4)..])),
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data[(offset + 8)..])));
            offset += 12;
        }

        try
        {
            return new HdrEnvironment(width, height, pixels);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException("Cooked HDR environment contains invalid pixel values.", exception);
        }
    }

    private static HdrEnvironment ImportRadiance(ReadOnlySpan<byte> data)
    {
        using var stream = new MemoryStream(data.ToArray(), writable: false);
        using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);
        string? firstLine = ReadAsciiLine(reader);
        if (firstLine is not ("#?RADIANCE" or "#?RGBE"))
        {
            throw new InvalidDataException("Invalid Radiance HDR signature.");
        }

        bool formatFound = false;
        while (ReadAsciiLine(reader) is { } line && line.Length != 0)
        {
            if (line.StartsWith("FORMAT=", StringComparison.Ordinal))
            {
                if (line != "FORMAT=32-bit_rle_rgbe")
                {
                    throw new InvalidDataException($"Unsupported Radiance HDR encoding '{line}'.");
                }

                formatFound = true;
            }
            else if (line.StartsWith("PRIMARIES=", StringComparison.Ordinal))
            {
                ValidateRadiancePrimaries(line["PRIMARIES=".Length..]);
            }
        }

        if (!formatFound)
        {
            throw new InvalidDataException("Radiance HDR header is missing FORMAT=32-bit_rle_rgbe.");
        }

        string resolution = ReadAsciiLine(reader)
            ?? throw new InvalidDataException("Radiance HDR header is missing its resolution.");
        string[] fields = resolution.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 4
            || fields[0].Length != 2
            || fields[2].Length != 2
            || fields[0][1] != 'Y'
            || fields[2][1] != 'X'
            || !int.TryParse(fields[1], out int height)
            || !int.TryParse(fields[3], out int width)
            || width <= 0
            || height <= 0
            || (fields[0][0] != '-' && fields[0][0] != '+')
            || (fields[2][0] != '-' && fields[2][0] != '+'))
        {
            throw new InvalidDataException($"Unsupported Radiance HDR resolution/orientation '{resolution}'.");
        }

        var pixels = new Vector3[checked(width * height)];
        byte[] scanline = new byte[checked(width * 4)];
        for (int fileY = 0; fileY < height; fileY++)
        {
            ReadRadianceScanline(reader, width, scanline);
            int y = fields[0][0] == '-' ? fileY : height - 1 - fileY;
            for (int fileX = 0; fileX < width; fileX++)
            {
                int x = fields[2][0] == '+' ? fileX : width - 1 - fileX;
                int source = fileX * 4;
                byte exponent = scanline[source + 3];
                Vector3 value = exponent == 0
                    ? Vector3.Zero
                    : new Vector3(scanline[source], scanline[source + 1], scanline[source + 2])
                        * MathF.Pow(2.0f, exponent - 136);
                pixels[y * width + x] = value;
            }
        }

        return new HdrEnvironment(width, height, pixels);
    }

    private static void ReadRadianceScanline(BinaryReader reader, int width, byte[] output)
    {
        byte first = reader.ReadByte();
        byte second = reader.ReadByte();
        byte third = reader.ReadByte();
        byte fourth = reader.ReadByte();
        if (width is >= 8 and <= 32767 && first == 2 && second == 2 && (third & 0x80) == 0)
        {
            int encodedWidth = (third << 8) | fourth;
            if (encodedWidth != width)
            {
                throw new InvalidDataException("Radiance HDR scanline width does not match the resolution.");
            }

            byte[] channel = new byte[width];
            for (int component = 0; component < 4; component++)
            {
                int position = 0;
                while (position < width)
                {
                    byte code = reader.ReadByte();
                    if (code > 128)
                    {
                        int runLength = code - 128;
                        if (runLength == 0 || position + runLength > width)
                        {
                            throw new InvalidDataException("Invalid Radiance HDR run-length packet.");
                        }

                        byte value = reader.ReadByte();
                        channel.AsSpan(position, runLength).Fill(value);
                        position += runLength;
                    }
                    else
                    {
                        int literalLength = code;
                        if (literalLength == 0 || position + literalLength > width)
                        {
                            throw new InvalidDataException("Invalid Radiance HDR literal packet.");
                        }

                        ReadExactly(reader, channel.AsSpan(position, literalLength));
                        position += literalLength;
                    }
                }

                for (int x = 0; x < width; x++)
                {
                    output[x * 4 + component] = channel[x];
                }

            }

            return;
        }

        output[0] = first;
        output[1] = second;
        output[2] = third;
        output[3] = fourth;
        ReadExactly(reader, output.AsSpan(4));
    }

    private static HdrEnvironment ImportOpenExr(ReadOnlySpan<byte> data)
    {
        using var stream = new MemoryStream(data.ToArray(), writable: false);
        using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);
        _ = reader.ReadUInt32();
        int version = reader.ReadInt32();
        if ((version & 0xff) != 2 || (version & 0x1a00) != 0)
        {
            throw new InvalidDataException("Unsupported OpenEXR version or tiled/deep/multipart image encoding.");
        }

        var channels = new List<ExrChannel>();
        int minX = 0, minY = 0, maxX = -1, maxY = -1;
        byte? compression = null;
        byte? lineOrder = null;
        Span<float> chromaticities = stackalloc float[ChromaticityComponentCount];
        while (true)
        {
            string name = ReadCString(reader);
            if (name.Length == 0)
            {
                break;
            }

            string type = ReadCString(reader);
            int size = reader.ReadInt32();
            if (size < 0 || size > stream.Length - stream.Position)
            {
                throw new InvalidDataException($"Invalid OpenEXR attribute size for '{name}'.");
            }

            long end = stream.Position + size;
            switch (name)
            {
                case "channels" when type == "chlist":
                    ReadExrChannels(reader, channels, end);
                    break;
                case "compression" when type == "compression" && size == 1:
                    compression = reader.ReadByte();
                    break;
                case "dataWindow" when type == "box2i" && size == 16:
                    minX = reader.ReadInt32();
                    minY = reader.ReadInt32();
                    maxX = reader.ReadInt32();
                    maxY = reader.ReadInt32();
                    break;
                case "lineOrder" when type == "lineOrder" && size == 1:
                    lineOrder = reader.ReadByte();
                    break;
                case "chromaticities":
                    if (type != "chromaticities" || size != ChromaticityComponentCount * sizeof(float))
                    {
                        throw new InvalidDataException(
                            "Unsupported OpenEXR chromaticities attribute encoding; expected eight chromaticity floats.");
                    }

                    for (int i = 0; i < chromaticities.Length; i++)
                    {
                        chromaticities[i] = reader.ReadSingle();
                    }

                    ValidateChromaticities(chromaticities, "OpenEXR chromaticities");
                    break;
                default:
                    break;
            }

            stream.Position = end;
        }

        if (channels.Count == 0 || compression is null || lineOrder is null || maxX < minX || maxY < minY)
        {
            throw new InvalidDataException("OpenEXR is missing required channels, compression, line order, or data window.");
        }

        if (compression != 0)
        {
            throw new InvalidDataException(
                $"Unsupported OpenEXR compression method {compression}; only uncompressed scanline EXR is supported.");
        }

        if (lineOrder.Value > 2)
        {
            throw new InvalidDataException($"Unsupported OpenEXR line order {lineOrder}.");
        }

        ExrChannel? red = channels.Find(channel => channel.Name == "R");
        ExrChannel? green = channels.Find(channel => channel.Name == "G");
        ExrChannel? blue = channels.Find(channel => channel.Name == "B");
        if (red is null || green is null || blue is null)
        {
            throw new InvalidDataException("OpenEXR environment must contain R, G, and B channels.");
        }

        int width;
        int height;
        try
        {
            width = checked(maxX - minX + 1);
            height = checked(maxY - minY + 1);
            _ = checked(width * height);
        }
        catch (OverflowException exception)
        {
            throw new InvalidDataException("OpenEXR data window dimensions are too large.", exception);
        }

        long[] scanlineOffsets = new long[height];
        for (int y = 0; y < height; y++)
        {
            scanlineOffsets[y] = reader.ReadInt64();
            if (scanlineOffsets[y] < stream.Position || scanlineOffsets[y] > stream.Length - 8)
            {
                throw new InvalidDataException("OpenEXR scanline offset is outside the file.");
            }
        }

        var pixels = new Vector3[checked(width * height)];
        var rowsSeen = new bool[height];
        foreach (long offset in scanlineOffsets)
        {
            stream.Position = offset;
            int fileY = reader.ReadInt32();
            int chunkSize = reader.ReadInt32();
            int row = fileY - minY;
            int expectedSize = 0;
            foreach (ExrChannel channel in channels)
            {
                expectedSize = checked(expectedSize + width * channel.BytesPerSample);
            }

            if (row < 0 || row >= height || rowsSeen[row] || chunkSize != expectedSize
                || chunkSize > stream.Length - stream.Position)
            {
                throw new InvalidDataException("Invalid or duplicate OpenEXR scanline chunk.");
            }

            rowsSeen[row] = true;
            int targetY = row;
            foreach (ExrChannel channel in channels)
            {
                for (int x = 0; x < width; x++)
                {
                    float value = channel.PixelType switch
                    {
                        1 => (float)BitConverter.UInt16BitsToHalf(reader.ReadUInt16()),
                        2 => reader.ReadSingle(),
                        _ => throw new InvalidDataException(
                            $"Unsupported OpenEXR pixel type {channel.PixelType} in channel '{channel.Name}'."),
                    };
                    if (channel.Name == "R")
                    {
                        SetChannel(pixels, targetY * width + x, 0, value);
                    }
                    else if (channel.Name == "G")
                    {
                        SetChannel(pixels, targetY * width + x, 1, value);
                    }
                    else if (channel.Name == "B")
                    {
                        SetChannel(pixels, targetY * width + x, 2, value);
                    }
                }
            }
        }

        if (Array.Exists(rowsSeen, seen => !seen))
        {
            throw new InvalidDataException("OpenEXR scanline table does not cover the data window.");
        }

        return new HdrEnvironment(width, height, pixels);
    }

    private static void ReadExrChannels(BinaryReader reader, List<ExrChannel> channels, long end)
    {
        while (reader.BaseStream.Position < end)
        {
            string name = ReadCString(reader);
            if (name.Length == 0)
            {
                if (reader.BaseStream.Position != end)
                {
                    throw new InvalidDataException("Malformed OpenEXR channel list.");
                }

                return;
            }

            int pixelType = reader.ReadInt32();
            _ = reader.ReadByte();
            reader.ReadBytes(3);
            int xSampling = reader.ReadInt32();
            int ySampling = reader.ReadInt32();
            if (pixelType is not (1 or 2) || xSampling != 1 || ySampling != 1)
            {
                throw new InvalidDataException(
                    $"Unsupported OpenEXR channel encoding for '{name}' (pixel type {pixelType}, sampling {xSampling}x{ySampling}).");
            }

            if (channels.Exists(channel => channel.Name == name))
            {
                throw new InvalidDataException($"Duplicate OpenEXR channel '{name}'.");
            }

            channels.Add(new ExrChannel(name, pixelType));
        }

        throw new InvalidDataException("OpenEXR channel list is missing its terminator.");
    }

    private static void SetChannel(Vector3[] pixels, int index, int channel, float value)
    {
        Vector3 pixel = pixels[index];
        if (channel == 0)
        {
            pixel.X = value;
        }
        else if (channel == 1)
        {
            pixel.Y = value;
        }
        else
        {
            pixel.Z = value;
        }

        pixels[index] = pixel;
    }

    private static string? ReadAsciiLine(BinaryReader reader)
    {
        var bytes = new List<byte>();
        while (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            byte value = reader.ReadByte();
            if (value == '\n')
            {
                if (bytes.Count > 0 && bytes[^1] == '\r')
                {
                    bytes.RemoveAt(bytes.Count - 1);
                }

                return Encoding.ASCII.GetString(bytes.ToArray());
            }

            bytes.Add(value);
        }

        return bytes.Count == 0 ? null : Encoding.ASCII.GetString(bytes.ToArray());
    }

    private static void ValidateRadiancePrimaries(string value)
    {
        string[] fields = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        Span<float> chromaticities = stackalloc float[ChromaticityComponentCount];
        if (fields.Length != chromaticities.Length)
        {
            throw new InvalidDataException(
                "Unsupported Radiance PRIMARIES metadata; expected eight Rec.709 chromaticity values.");
        }

        for (int i = 0; i < fields.Length; i++)
        {
            if (!float.TryParse(fields[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float chromaticity)
                || !float.IsFinite(chromaticity))
            {
                throw new InvalidDataException(
                    "Unsupported Radiance PRIMARIES metadata; values must be finite invariant-culture numbers.");
            }

            chromaticities[i] = chromaticity;
        }

        ValidateChromaticities(chromaticities, "Radiance PRIMARIES");
    }

    private static void ValidateChromaticities(ReadOnlySpan<float> values, string metadataName)
    {
        ReadOnlySpan<float> rec709 = Rec709Chromaticities;
        for (int i = 0; i < rec709.Length; i++)
        {
            if (!float.IsFinite(values[i]) || MathF.Abs(values[i] - rec709[i]) > ChromaticityTolerance)
            {
                throw new InvalidDataException(
                    $"Unsupported {metadataName}: only linear Rec.709 primaries with D65 white are supported.");
            }
        }
    }

    private static string ReadCString(BinaryReader reader)
    {
        var bytes = new List<byte>();
        while (true)
        {
            byte value;
            try
            {
                value = reader.ReadByte();
            }
            catch (EndOfStreamException exception)
            {
                throw new InvalidDataException("Unexpected end of OpenEXR header.", exception);
            }

            if (value == 0)
            {
                return Encoding.ASCII.GetString(bytes.ToArray());
            }

            bytes.Add(value);
            if (bytes.Count > 255)
            {
                throw new InvalidDataException("OpenEXR attribute name exceeds the supported length.");
            }
        }
    }

    private static void ReadExactly(BinaryReader reader, Span<byte> destination)
    {
        int read = reader.Read(destination);
        while (read < destination.Length)
        {
            int count = reader.Read(destination[read..]);
            if (count == 0)
            {
                throw new EndOfStreamException("Unexpected end of HDR image data.");
            }

            read += count;
        }
    }

    private sealed record ExrChannel(string Name, int PixelType)
    {
        public int BytesPerSample => PixelType == 1 ? 2 : 4;
    }
}
