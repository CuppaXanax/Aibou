using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace Aibou.Rendering.Reference;

/// <summary>Stores per-pixel radiance means and variance for an adaptive path-traced image.</summary>
public sealed class PathFilm
{
    private const int Version = 1;
    private const int HeaderSize = 28;
    private const int RecordSize = sizeof(int) + (sizeof(double) * 4);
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
    }

    /// <summary>Gets the image width in pixels.</summary>
    public int Width { get; }

    /// <summary>Gets the image height in pixels.</summary>
    public int Height { get; }

    /// <summary>Gets the scene fingerprint associated with this film.</summary>
    public ulong Fingerprint { get; }

    /// <summary>Gets the current per-pixel arithmetic mean in linear RGB.</summary>
    public ReadOnlySpan<Vector3> Pixels => _pixels;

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
    {
        int index = ValidatePixel(pixel);
        if (!IsValidRadiance(radiance))
        {
            throw new ArgumentOutOfRangeException(nameof(radiance), "Radiance components must be finite and non-negative.");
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
            if (version != Version)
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

            long expectedLength = checked(((long)pixelCount * RecordSize) + ChecksumSize);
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
                stream.ReadExactly(record);
                hash.AppendData(record);

                int count = BinaryPrimitives.ReadInt32LittleEndian(record);
                double red = BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(record[4..]));
                double green = BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(record[12..]));
                double blue = BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(record[20..]));
                double m2 = BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(record[28..]));
                if (count < 0
                    || !double.IsFinite(red) || red < 0d || red > float.MaxValue
                    || !double.IsFinite(green) || green < 0d || green > float.MaxValue
                    || !double.IsFinite(blue) || blue < 0d || blue > float.MaxValue
                    || !double.IsFinite(m2) || m2 < 0d
                    || (count == 0 && (red != 0d || green != 0d || blue != 0d || m2 != 0d))
                    || (count < 2 && m2 != 0d))
                {
                    throw new InvalidDataException($"Invalid path film statistics at pixel {i}.");
                }

                film._sampleCounts[i] = count;
                film._meanRed[i] = red;
                film._meanGreen[i] = green;
                film._meanBlue[i] = blue;
                film._luminanceM2[i] = m2;
                film._pixels[i] = new Vector3((float)red, (float)green, (float)blue);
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
