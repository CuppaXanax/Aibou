namespace Aibou.Plugin.FFmpeg;

/// <summary>Deterministic playback-rate and loop mapping for frame-indexed video.</summary>
public sealed record FfmpegPlaybackOptions
{
    /// <summary>Creates playback mapping options.</summary>
    public FfmpegPlaybackOptions(double playbackRate = 1, bool loop = false)
    {
        if (!double.IsFinite(playbackRate) || playbackRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(playbackRate));
        }

        PlaybackRate = playbackRate;
        Loop = loop;
    }

    /// <summary>Gets source frames advanced per requested playback frame.</summary>
    public double PlaybackRate { get; }

    /// <summary>Gets whether playback wraps at the known source frame count.</summary>
    public bool Loop { get; }

    /// <summary>Maps a nonnegative playback frame to a source frame.</summary>
    public bool TryMapSourceFrame(long playbackFrame, long sourceFrameCount, out long sourceFrame)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(playbackFrame);
        ArgumentOutOfRangeException.ThrowIfNegative(sourceFrameCount);
        double mapped = Math.Floor(playbackFrame * PlaybackRate);
        if (!double.IsFinite(mapped) || mapped > long.MaxValue)
        {
            throw new OverflowException("Playback frame mapping exceeds the supported frame index range.");
        }

        long index = (long)mapped;
        if (Loop)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceFrameCount);
            sourceFrame = index % sourceFrameCount;
            return true;
        }

        sourceFrame = index;
        return sourceFrameCount == 0 || index < sourceFrameCount;
    }
}
