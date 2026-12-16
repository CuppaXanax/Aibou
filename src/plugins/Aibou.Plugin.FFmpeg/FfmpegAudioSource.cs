using Aibou.Core.Time;
using Aibou.Media;

namespace Aibou.Plugin.FFmpeg;

/// <summary>Timestamped PCM16 audio decoder with sample-frame-accurate seeking.</summary>
public sealed class FfmpegAudioSource
{
    private readonly FfmpegMediaBackend _backend;
    private readonly string _inputPath;

    internal FfmpegAudioSource(FfmpegMediaBackend backend, string inputPath, FfmpegAudioMetadata metadata)
    {
        _backend = backend;
        _inputPath = inputPath;
        Metadata = metadata;
    }

    /// <summary>Gets the stream metadata discovered at open time.</summary>
    public FfmpegAudioMetadata Metadata { get; }

    /// <summary>Decodes a bounded number of sample frames from an absolute sample-frame boundary.</summary>
    public Task<MediaBuffer> ReadSampleFramesAsync(
        long startSampleFrame,
        int sampleFrameCount,
        CancellationToken cancellationToken = default) =>
        _backend.DecodeAudioBufferAsync(_inputPath, Metadata, startSampleFrame, sampleFrameCount, cancellationToken);

    /// <summary>Decodes audio at an absolute file-relative time, flooring to the containing sample boundary.</summary>
    public Task<MediaBuffer> ReadAtAsync(
        TimeSpan position,
        int sampleFrameCount,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(position.Ticks);

        long startSampleFrame = new FrameRate(checked((int)TimeSpan.TicksPerSecond))
            .ConvertFloor(position.Ticks, new FrameRate(Metadata.SampleRate));
        return ReadSampleFramesAsync(startSampleFrame, sampleFrameCount, cancellationToken);
    }
}
