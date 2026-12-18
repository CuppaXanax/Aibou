namespace Aibou.Audio;

/// <summary>
/// Holds decoded 16-bit signed linear PCM audio samples extracted from a RIFF/WAVE container.
/// </summary>
public sealed class Wav16PcmData
{
    /// <summary>
    /// Gets the sample rate in hertz (for example, 44100 or 48000).
    /// </summary>
    public int SampleRate { get; }

    /// <summary>
    /// Gets the number of interleaved audio channels (1 for mono, 2 for stereo).
    /// </summary>
    public int Channels { get; }

    /// <summary>
    /// Gets the raw interleaved 16-bit little-endian signed PCM byte payload.
    /// </summary>
    public byte[] Pcm16Bytes { get; }

    /// <summary>
    /// Gets the total number of sample frames across all channels.
    /// </summary>
    public int SampleFrameCount => Channels > 0 ? Pcm16Bytes.Length / (Channels * 2) : 0;

    /// <summary>
    /// Gets the playback duration in seconds.
    /// </summary>
    public double DurationSeconds => SampleRate > 0 ? (double)SampleFrameCount / SampleRate : 0.0;

    /// <summary>
    /// Initializes a new instance of the <see cref="Wav16PcmData"/> class.
    /// </summary>
    public Wav16PcmData(int sampleRate, int channels, byte[] pcm16Bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        if (channels is < 1 or > 2)
        {
            throw new ArgumentOutOfRangeException(nameof(channels), "PCM audio must have one or two channels.");
        }

        ArgumentNullException.ThrowIfNull(pcm16Bytes);
        if (pcm16Bytes.Length == 0 || pcm16Bytes.Length % (channels * sizeof(short)) != 0)
        {
            throw new ArgumentException("PCM data must contain at least one complete sample frame.", nameof(pcm16Bytes));
        }

        SampleRate = sampleRate;
        Channels = channels;
        Pcm16Bytes = pcm16Bytes;
    }

    /// <summary>
    /// Converts the interleaved 16-bit signed PCM payload into normalized interleaved 32-bit floating-point samples in <c>[-1, 1]</c>.
    /// </summary>
    public float[] ToInterleavedFloat32()
    {
        int sampleCount = Pcm16Bytes.Length / 2;
        var result = new float[sampleCount];
        const float scale = 1.0f / 32768.0f;
        for (int i = 0; i < sampleCount; i++)
        {
            short sample = (short)(Pcm16Bytes[i * 2] | (Pcm16Bytes[i * 2 + 1] << 8));
            result[i] = sample * scale;
        }
        return result;
    }
}
