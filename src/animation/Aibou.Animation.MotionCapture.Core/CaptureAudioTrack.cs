namespace Aibou.Animation.MotionCapture;

using Aibou.Core.Time;

/// <summary>Owned interleaved floating-point audio samples on the take's session timeline.</summary>
public sealed class CaptureAudioTrack
{
    private readonly float[] _samples;

    /// <summary>Creates an audio track and copies its interleaved samples.</summary>
    public CaptureAudioTrack(
        string actorId,
        string streamId,
        long startTicks,
        FrameRate sampleRate,
        int channelCount,
        ReadOnlySpan<float> interleavedSamples)
    {
        ArgumentNullException.ThrowIfNull(actorId);
        if (actorId.Length != 0 && string.IsNullOrWhiteSpace(actorId))
        {
            throw new ArgumentException("Actor identifier must be nonempty or empty for ambient audio.", nameof(actorId));
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(streamId);
        if (sampleRate.Numerator <= 0)
        {
            throw new ArgumentException("The sample rate must be initialized.", nameof(sampleRate));
        }

        if (channelCount is < 1 or > 64)
        {
            throw new ArgumentOutOfRangeException(nameof(channelCount));
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            interleavedSamples.Length,
            MotionCaptureTake.MaximumAudioScalars,
            nameof(interleavedSamples));
        if (interleavedSamples.Length % channelCount != 0)
        {
            throw new ArgumentException("Audio data must contain whole interleaved sample frames.", nameof(interleavedSamples));
        }

        for (int i = 0; i < interleavedSamples.Length; i++)
        {
            if (!float.IsFinite(interleavedSamples[i]))
            {
                throw new ArgumentException("Audio samples must be finite.", nameof(interleavedSamples));
            }
        }

        ActorId = actorId;
        StreamId = streamId;
        StartTicks = startTicks;
        SampleRate = sampleRate;
        ChannelCount = channelCount;
        _samples = interleavedSamples.ToArray();
    }

    /// <summary>Gets the associated actor, or an empty string for non-dialogue audio.</summary>
    public string ActorId { get; }
    /// <summary>Gets the stable audio stream identifier.</summary>
    public string StreamId { get; }
    /// <summary>Gets the absolute session start tick.</summary>
    public long StartTicks { get; }
    /// <summary>Gets audio sample frames per second.</summary>
    public FrameRate SampleRate { get; }
    /// <summary>Gets the number of interleaved channels.</summary>
    public int ChannelCount { get; }
    /// <summary>Gets the audio frame count, excluding interleaved channels.</summary>
    public int SampleFrameCount => _samples.Length / ChannelCount;
    /// <summary>Gets an immutable view of interleaved samples.</summary>
    public ReadOnlySpan<float> InterleavedSamples => _samples;
}
