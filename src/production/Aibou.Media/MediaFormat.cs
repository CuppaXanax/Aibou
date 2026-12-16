using Aibou.Core.Time;

namespace Aibou.Media;

/// <summary>Describes a stream's container, codec, clock and sample layout.</summary>
public sealed record MediaFormat
{
    /// <summary>Creates a media format.</summary>
    public MediaFormat(
        MediaStreamKind kind,
        string container,
        string codec,
        FrameRate timeBase,
        int width = 0,
        int height = 0,
        int sampleRate = 0,
        int channels = 0,
        string? pixelFormat = null,
        string? sampleFormat = null,
        string? colorSpace = null,
        string? colorRange = null,
        string? transferFunction = null,
        string? alphaMode = null)
    {
        if (kind is not MediaStreamKind.Audio and not MediaStreamKind.Video)
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(container);
        ArgumentException.ThrowIfNullOrWhiteSpace(codec);
        if (timeBase.Numerator <= 0 || timeBase.Denominator <= 0)
        {
            throw new ArgumentException("A valid time base is required.", nameof(timeBase));
        }

        if (width < 0 || height < 0 || sampleRate < 0 || channels < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Media dimensions and rates cannot be negative.");
        }

        if (kind == MediaStreamKind.Video && ((width == 0) != (height == 0)))
        {
            throw new ArgumentException("Video width and height must both be specified or omitted.");
        }

        if (kind == MediaStreamKind.Video && (sampleRate != 0 || channels != 0 || sampleFormat is not null))
        {
            throw new ArgumentException("Audio properties cannot be set on a video format.");
        }

        if (kind == MediaStreamKind.Audio && ((sampleRate == 0) != (channels == 0)))
        {
            throw new ArgumentException("Audio sample rate and channel count must both be specified or omitted.");
        }

        if (colorSpace is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(colorSpace);
        }

        if (colorRange is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(colorRange);
        }

        if (transferFunction is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(transferFunction);
        }

        if (alphaMode is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(alphaMode);
        }

        if (kind == MediaStreamKind.Audio
            && (width != 0 || height != 0 || pixelFormat is not null || colorSpace is not null ||
                colorRange is not null || transferFunction is not null || alphaMode is not null))
        {
            throw new ArgumentException("Video properties cannot be set on an audio format.");
        }

        Kind = kind;
        Container = container;
        Codec = codec;
        TimeBase = timeBase;
        Width = width;
        Height = height;
        SampleRate = sampleRate;
        Channels = channels;
        PixelFormat = pixelFormat;
        SampleFormat = sampleFormat;
        ColorSpace = colorSpace;
        ColorRange = colorRange;
        TransferFunction = transferFunction;
        AlphaMode = alphaMode;
    }

    /// <summary>Gets the stream kind.</summary>
    public MediaStreamKind Kind { get; }

    /// <summary>Gets the container name.</summary>
    public string Container { get; }

    /// <summary>Gets the codec name.</summary>
    public string Codec { get; }

    /// <summary>Gets the timestamp clock rate.</summary>
    public FrameRate TimeBase { get; }

    /// <summary>Gets video width, or zero when unspecified.</summary>
    public int Width { get; }

    /// <summary>Gets video height, or zero when unspecified.</summary>
    public int Height { get; }

    /// <summary>Gets audio sample frames per second, or zero when unspecified.</summary>
    public int SampleRate { get; }

    /// <summary>Gets audio channels, or zero when unspecified.</summary>
    public int Channels { get; }

    /// <summary>Gets the pixel format, if specified.</summary>
    public string? PixelFormat { get; }

    /// <summary>Gets the sample format, if specified.</summary>
    public string? SampleFormat { get; }

    /// <summary>Gets the color-space metadata, if specified for video.</summary>
    public string? ColorSpace { get; }

    /// <summary>Gets the color-range metadata, if specified for video.</summary>
    public string? ColorRange { get; }

    /// <summary>Signal transfer characteristic, e.g. iec61966-2-1 or bt709; null when unspecified.</summary>
    public string? TransferFunction { get; }

    /// <summary>Alpha representation, e.g. straight, premultiplied or opaque; null when unspecified.</summary>
    public string? AlphaMode { get; }
}
