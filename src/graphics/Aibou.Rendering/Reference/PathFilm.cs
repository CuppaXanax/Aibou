using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace Aibou.Rendering.Reference;

/// <summary>Stores per-pixel radiance means and variance for an adaptive path-traced image.</summary>
public sealed class PathFilm
{
    private const int Version = 2;
    private const int HeaderSize = 28;
    private const int AovFloatCount = 13;
    private const int RecordSize = sizeof(int) + (sizeof(double) * 4) + (sizeof(float) * AovFloatCount);
    private const int LegacyRecordSize = sizeof(int) + (sizeof(double) * 4);
    private const int ChecksumSize = 32;
    private const int MaximumWidth = 3840;
    private const int MaximumHeight = 3840;
    private const int MaximumPixelCount = 3840 * 2160;
    private static ReadOnlySpan<byte> Magic => "AIBFILM1"u8;

    private readonly int[] _sampleCounts;
    private readonly double[] _meanRed;
    private readonly double[] _meanGreen;
    private readonly double[] _meanBlue;
    private readonly double[] _luminanceM2;
    private readonly Vector3[] _pixels;
    private readonly Vector3[] _albedo;
    private readonly Vector3[] _worldNormal;
    private readonly Vector3[] _direct;
    private readonly Vector3[] _indirect;
    private readonly float[] _depth;

    /// <summary>Creates a film for the specified image dimensions and scene fingerprint.</summary>
    /// <param name="width">The image width, up to 3840 pixels.</param>
    /// <param name="height">The image height, up to 3840 pixels.</param>
    /// <param name="fingerprint">The scene fingerprint required to resume this film.</param>
    /// <exception cref="ArgumentOutOfRangeException">The dimensions are not positive or exceed UHD bounds.</exception>
    public PathFilm(int width, int height, ulong fingerprint)
    {
        int pixelCount = ValidateDimensions(width, height);
        Width = width;
        Height = height;
        Fingerprint = fingerprint;
        _sampleCounts = new int[pixelCount];
        _meanRed = new double[pixelCount];
        _meanGreen = new double[pixelCount];
        _meanBlue = new double[pixelCount];
        _luminanceM2 = new double[pixelCount];
        _pixels = new Vector3[pixelCount];
        _albedo = new Vector3[pixelCount];
        _worldNormal = new Vector3[pixelCount];
        _direct = new Vector3[pixelCount];
        _indirect = new Vector3[pixelCount];
        _depth = new float[pixelCount];
    }

    /// <summary>Gets the image width in pixels.</summary>
    public int Width { get; }

    /// <summary>Gets the image height in pixels.</summary>
    public int Height { get; }

    /// <summary>Gets the scene fingerprint associated with this film.</summary>
    public ulong Fingerprint { get; }

    /// <summary>Gets the current per-pixel arithmetic mean in linear RGB.</summary>
    public ReadOnlySpan<Vector3> Pixels => _pixels;

    /// <summary>Gets the per-pixel mean first-hit base reflectance.</summary>
    public ReadOnlySpan<Vector3> Albedo => _albedo;

    /// <summary>Gets the per-pixel mean first-hit world-space shading normal.</summary>
    public ReadOnlySpan<Vector3> WorldNormal => _worldNormal;

    /// <summary>Gets the per-pixel mean first-bounce direct radiance.</summary>
    public ReadOnlySpan<Vector3> Direct => _direct;

    /// <summary>Gets the per-pixel mean radiance from secondary interactions.</summary>
    public ReadOnlySpan<Vector3> Indirect => _indirect;

    /// <summary>Gets the per-pixel mean first-hit ray distance in metres.</summary>
    public ReadOnlySpan<float> Depth => _depth;

    /// <summary>Gets the number of observations accumulated at a row-major pixel index.</summary>
    public int SampleCount(int pixel) => _sampleCounts[ValidatePixel(pixel)];

    /// <summary>Returns whether the pixel needs more samples to meet the requested error threshold.</summary>
    public bool NeedsSample(int pixel, int minimum, int maximum, float relativeError, float absoluteError)
    {
        int index = ValidatePixel(pixel);
        if (minimum < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(minimum), "Minimum samples must be positive.");
        }

        if (maximum < minimum)
        {
            throw new ArgumentOutOfRangeException(nameof(maximum), "Maximum samples must be at least the minimum.");
        }

        if (!float.IsFinite(relativeError) || relativeError < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(relativeError), "Relative error must be finite and non-negative.");
        }

        if (!float.IsFinite(absoluteError) || absoluteError < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(absoluteError), "Absolute error must be finite and non-negative.");
        }

        int count = _sampleCounts[index];
        if (count < minimum)
        {
            return true;
        }

        if (count >= maximum)
        {
            return false;
        }

        if (count < 2)
        {
            return true;
        }

        double standardError = Math.Sqrt(_luminanceM2[index] / (count - 1) / count);
        double meanLuminance = (0.2126d * _meanRed[index])
            + (0.7152d * _meanGreen[index])
            + (0.0722d * _meanBlue[index]);
        double threshold = absoluteError + (relativeError * meanLuminance);
        return standardError > threshold;
    }

    /// <summary>Adds one finite, non-negative linear-radiance observation to a pixel.</summary>
    public void AddSample(int pixel, Vector3 radiance)
        => AddSample(pixel, radiance, default);

    /// <summary>Adds one radiance observation and its denoiser-ready first-hit and lighting AOVs.</summary>
    public void AddSample(int pixel, Vector3 radiance, in PathLayers layers)
    {
        int index = ValidatePixel(pixel);
        if (!IsValidRadiance(radiance))
        {
            throw new ArgumentOutOfRangeException(nameof(radiance), "Radiance components must be finite and non-negative.");
        }
        if (!IsFinite(layers.Albedo) || !IsFinite(layers.Normal) ||
            !IsValidRadiance(layers.Direct) || !IsValidRadiance(layers.Indirect) ||
            !float.IsFinite(layers.Depth) || layers.Depth < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(layers), "AOV values must be finite and radiance channels non-negative.");
        }

        int oldCount = _sampleCounts[index];
        if (oldCount == int.MaxValue)
        {
            throw new InvalidOperationException("The pixel has reached the maximum supported sample count.");
        }

        int count = oldCount + 1;
        double inverseCount = 1d / count;
        double red = radiance.X;
        double green = radiance.Y;
        double blue = radiance.Z;
        double previousMean = (0.2126d * _meanRed[index])
            + (0.7152d * _meanGreen[index])
            + (0.0722d * _meanBlue[index]);
        _meanRed[index] += (red - _meanRed[index]) * inverseCount;
        _meanGreen[index] += (green - _meanGreen[index]) * inverseCount;
        _meanBlue[index] += (blue - _meanBlue[index]) * inverseCount;

        double luminance = (0.2126d * red) + (0.7152d * green) + (0.0722d * blue);
        double nextMean = (0.2126d * _meanRed[index])
            + (0.7152d * _meanGreen[index])
            + (0.0722d * _meanBlue[index]);
        _luminanceM2[index] = Math.Max(
            0d,
            _luminanceM2[index] + ((luminance - previousMean) * (luminance - nextMean)));
        _sampleCounts[index] = count;
        _pixels[index] = new Vector3((float)_meanRed[index], (float)_meanGreen[index], (float)_meanBlue[index]);
        float weight = 1f / count;
        _albedo[index] += (layers.Albedo - _albedo[index]) * weight;
        _worldNormal[index] += (layers.Normal - _worldNormal[index]) * weight;
        _direct[index] += (layers.Direct - _direct[index]) * weight;
        _indirect[index] += (layers.Indirect - _indirect[index]) * weight;
        _depth[index] += (layers.Depth - _depth[index]) * weight;
    }

    /// <summary>Writes a deterministic, versioned checkpoint followed by its SHA-256 integrity digest.</summary>
    public void Save(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanWrite)
        {
            throw new ArgumentException("The stream must be writable.", nameof(stream));
        }

        Span<byte> header = stackalloc byte[HeaderSize];
        Magic.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header[8..], Version);
        BinaryPrimitives.WriteInt32LittleEndian(header[12..], Width);
        BinaryPrimitives.WriteInt32LittleEndian(header[16..], Height);
        BinaryPrimitives.WriteUInt64LittleEndian(header[20..], Fingerprint);

        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(header);
        stream.Write(header);

        Span<byte> record = stackalloc byte[RecordSize];
        for (int i = 0; i < _sampleCounts.Length; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(record, _sampleCounts[i]);
            BinaryPrimitives.WriteInt64LittleEndian(record[4..], BitConverter.DoubleToInt64Bits(_meanRed[i]));
            BinaryPrimitives.WriteInt64LittleEndian(record[12..], BitConverter.DoubleToInt64Bits(_meanGreen[i]));
            BinaryPrimitives.WriteInt64LittleEndian(record[20..], BitConverter.DoubleToInt64Bits(_meanBlue[i]));
            BinaryPrimitives.WriteInt64LittleEndian(record[28..], BitConverter.DoubleToInt64Bits(_luminanceM2[i]));
            int aovOffset = 36;
            WriteVector3(record, ref aovOffset, _albedo[i]);
            WriteVector3(record, ref aovOffset, _worldNormal[i]);
            WriteVector3(record, ref aovOffset, _direct[i]);
            WriteVector3(record, ref aovOffset, _indirect[i]);
            WriteSingle(record, ref aovOffset, _depth[i]);
            hash.AppendData(record);
            stream.Write(record);
        }

        stream.Write(hash.GetHashAndReset());
    }

    /// <summary>Loads and validates a checkpoint, including its fingerprint and integrity digest.</summary>
    public static PathFilm Load(Stream stream, ulong expectedFingerprint)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead)
        {
            throw new ArgumentException("The stream must be readable.", nameof(stream));
        }

        try
        {
            Span<byte> header = stackalloc byte[HeaderSize];
            stream.ReadExactly(header);
            if (!header[..8].SequenceEqual(Magic))
            {
                throw new InvalidDataException("Invalid path film header.");
            }

            int version = BinaryPrimitives.ReadInt32LittleEndian(header[8..]);
            if (version is not (1 or Version))
            {
                throw new InvalidDataException($"Unsupported path film version {version}.");
            }

            int width = BinaryPrimitives.ReadInt32LittleEndian(header[12..]);
            int height = BinaryPrimitives.ReadInt32LittleEndian(header[16..]);
            int pixelCount = ValidateDimensions(width, height);
            ulong fingerprint = BinaryPrimitives.ReadUInt64LittleEndian(header[20..]);
            if (fingerprint != expectedFingerprint)
            {
                throw new InvalidDataException("Path film fingerprint does not match the expected value.");
            }

            int recordSize = version == 1 ? LegacyRecordSize : RecordSize;
            long expectedLength = checked(((long)pixelCount * recordSize) + ChecksumSize);
            if (stream.CanSeek && stream.Length - stream.Position != expectedLength)
            {
                throw new InvalidDataException("Path film checkpoint has an invalid length.");
            }

            var film = new PathFilm(width, height, fingerprint);
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(header);

            Span<byte> record = stackalloc byte[RecordSize];
            for (int i = 0; i < pixelCount; i++)
            {
                Span<byte> currentRecord = record[..recordSize];
                stream.ReadExactly(currentRecord);
                hash.AppendData(currentRecord);

                int count = BinaryPrimitives.ReadInt32LittleEndian(record);
                double red = BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(record[4..]));
                double green = BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(record[12..]));
                double blue = BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(record[20..]));
                double m2 = BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(record[28..]));
                Vector3 albedo = default;
                Vector3 normal = default;
                Vector3 direct = default;
                Vector3 indirect = default;
                float depth = 0f;
                if (version >= 2)
                {
                    int aovOffset = LegacyRecordSize;
                    albedo = ReadVector3(currentRecord, ref aovOffset);
                    normal = ReadVector3(currentRecord, ref aovOffset);
                    direct = ReadVector3(currentRecord, ref aovOffset);
                    indirect = ReadVector3(currentRecord, ref aovOffset);
                    depth = ReadSingle(currentRecord, ref aovOffset);
                }
                if (count < 0
                    || !double.IsFinite(red) || red < 0d || red > float.MaxValue
                    || !double.IsFinite(green) || green < 0d || green > float.MaxValue
                    || !double.IsFinite(blue) || blue < 0d || blue > float.MaxValue
                    || !double.IsFinite(m2) || m2 < 0d
                    || (count == 0 && (red != 0d || green != 0d || blue != 0d || m2 != 0d))
                    || (count < 2 && m2 != 0d)
                    || !IsValidRadiance(albedo) || !IsFinite(normal)
                    || !IsValidRadiance(direct) || !IsValidRadiance(indirect)
                    || !float.IsFinite(depth) || depth < 0f)
                {
                    throw new InvalidDataException($"Invalid path film statistics at pixel {i}.");
                }

                film._sampleCounts[i] = count;
                film._meanRed[i] = red;
                film._meanGreen[i] = green;
                film._meanBlue[i] = blue;
                film._luminanceM2[i] = m2;
                film._pixels[i] = new Vector3((float)red, (float)green, (float)blue);
                film._albedo[i] = albedo;
                film._worldNormal[i] = normal;
                film._direct[i] = direct;
                film._indirect[i] = indirect;
                film._depth[i] = depth;
            }

            Span<byte> storedChecksum = stackalloc byte[ChecksumSize];
            stream.ReadExactly(storedChecksum);
            Span<byte> actualChecksum = stackalloc byte[ChecksumSize];
            if (!hash.TryGetHashAndReset(actualChecksum, out int bytesWritten)
                || bytesWritten != ChecksumSize
                || !CryptographicOperations.FixedTimeEquals(storedChecksum, actualChecksum))
            {
                throw new InvalidDataException("Path film checkpoint integrity check failed.");
            }

            if (stream.ReadByte() != -1)
            {
                throw new InvalidDataException("Path film checkpoint has trailing data.");
            }

            return film;
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception exception) when (
            exception is EndOfStreamException or OverflowException or ArgumentOutOfRangeException)
        {
            throw new InvalidDataException("Malformed path film checkpoint.", exception);
        }
    }

    private int ValidatePixel(int pixel)
    {
        if ((uint)pixel >= (uint)_sampleCounts.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(pixel));
        }

        return pixel;
    }

    private static bool IsValidRadiance(Vector3 radiance) =>
        float.IsFinite(radiance.X) && radiance.X >= 0f
        && float.IsFinite(radiance.Y) && radiance.Y >= 0f
        && float.IsFinite(radiance.Z) && radiance.Z >= 0f;

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private static void WriteVector3(Span<byte> destination, ref int offset, Vector3 value)
    {
        WriteSingle(destination, ref offset, value.X);
        WriteSingle(destination, ref offset, value.Y);
        WriteSingle(destination, ref offset, value.Z);
    }

    private static Vector3 ReadVector3(ReadOnlySpan<byte> source, ref int offset) =>
        new(ReadSingle(source, ref offset), ReadSingle(source, ref offset), ReadSingle(source, ref offset));

    private static void WriteSingle(Span<byte> destination, ref int offset, float value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(destination[offset..], BitConverter.SingleToInt32Bits(value));
        offset += sizeof(float);
    }

    private static float ReadSingle(ReadOnlySpan<byte> source, ref int offset)
    {
        float value = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(source[offset..]));
        offset += sizeof(float);
        return value;
    }

    internal static int ValidateDimensions(int width, int height)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Film width must be positive.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Film height must be positive.");
        }

        bool isUhdLandscape = width <= MaximumWidth && height <= 2160;
        bool isUhdPortrait = width <= 2160 && height <= MaximumHeight;
        long pixelCount = (long)width * height;
        if ((!isUhdLandscape && !isUhdPortrait) || pixelCount > MaximumPixelCount)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Path film dimensions must fit within UHD 3840x2160, in either orientation.");
        }

        return (int)pixelCount;
    }
}
