using Aibou.Core.Time;

namespace Aibou.Plugin.FFmpeg;

/// <summary>Video stream properties read from FFprobe.</summary>
public sealed class FfmpegVideoMetadata
{
    internal FfmpegVideoMetadata(
        int width,
        int height,
        FrameRate frameRate,
        FrameRate timestampRate,
        long frameCount,
        string pixelFormat,
        string? colorSpace,
        string? colorRange,
        string? transferFunction)
    {
        Width = width;
        Height = height;
        FrameRate = frameRate;
        TimestampRate = timestampRate;
        FrameCount = frameCount;
        PixelFormat = pixelFormat;
        ColorSpace = colorSpace;
        ColorRange = colorRange;
        TransferFunction = transferFunction;
    }

    /// <summary>Gets coded frame width.</summary>
    public int Width { get; }

    /// <summary>Gets coded frame height.</summary>
    public int Height { get; }

    /// <summary>Gets the average stream frame rate.</summary>
    public FrameRate FrameRate { get; }

    /// <summary>Gets the stream PTS clock rate.</summary>
    public FrameRate TimestampRate { get; }

    /// <summary>Gets the known frame count, or zero when the container does not provide it.</summary>
    public long FrameCount { get; }

    /// <summary>Gets the encoded pixel format reported by FFprobe.</summary>
    public string PixelFormat { get; }

    /// <summary>Gets the input color-space metadata, if present.</summary>
    public string? ColorSpace { get; }

    /// <summary>Gets the input color-range metadata, if present.</summary>
    public string? ColorRange { get; }

    /// <summary>Gets the source transfer characteristic reported by FFprobe, if specified.</summary>
    public string? TransferFunction { get; }
}
