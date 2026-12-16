using Aibou.Media;

namespace Aibou.Plugin.FFmpeg;

/// <summary>Frame-indexed FFmpeg video source with timestamp and color metadata.</summary>
public sealed class FfmpegVideoSource
{
    private readonly FfmpegMediaBackend _backend;
    private readonly string _inputPath;

    internal FfmpegVideoSource(FfmpegMediaBackend backend, string inputPath, FfmpegVideoMetadata metadata)
    {
        _backend = backend;
        _inputPath = inputPath;
        Metadata = metadata;
    }

    /// <summary>Gets the stream metadata discovered at open time.</summary>
    public FfmpegVideoMetadata Metadata { get; }

    /// <summary>Decodes one zero-based frame to a timestamped, tightly packed RGBA8 buffer.</summary>
    public Task<MediaBuffer> ReadFrameAsync(
        long frameIndex,
        FfmpegVideoColorSpace sourceColorSpace = FfmpegVideoColorSpace.Auto,
        FfmpegVideoColorRange sourceColorRange = FfmpegVideoColorRange.Auto,
        CancellationToken cancellationToken = default) =>
        _backend.DecodeVideoFrameRgbaAsync(
            _inputPath,
            Metadata,
            frameIndex,
            sourceColorSpace,
            sourceColorRange,
            cancellationToken);

    /// <summary>Reads a frame using playback-rate and loop mapping; returns null at non-looping end of stream.</summary>
    public async Task<MediaBuffer?> ReadPlaybackFrameAsync(
        long playbackFrame,
        FfmpegPlaybackOptions options,
        FfmpegVideoColorSpace sourceColorSpace = FfmpegVideoColorSpace.Auto,
        FfmpegVideoColorRange sourceColorRange = FfmpegVideoColorRange.Auto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.TryMapSourceFrame(playbackFrame, Metadata.FrameCount, out long sourceFrame))
        {
            return null;
        }

        return await ReadFrameAsync(sourceFrame, sourceColorSpace, sourceColorRange, cancellationToken).ConfigureAwait(false);
    }
}
