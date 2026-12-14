namespace Aibou.Audio.Music;

/// <summary>
/// Defines a seekable, chunked audio stream source that decodes interleaved float32 PCM frames with zero steady-state allocations.
/// </summary>
public interface IAudioStreamSource
{
    /// <summary>
    /// Gets the stream sample rate in Hertz.
    /// </summary>
    int SampleRate { get; }

    /// <summary>
    /// Gets the number of interleaved audio channels (<c>1</c> for mono, <c>2</c> for stereo).
    /// </summary>
    int Channels { get; }

    /// <summary>
    /// Gets the total number of audio frames in the stream.
    /// </summary>
    long TotalFrames { get; }

    /// <summary>
    /// Gets the current read cursor position in audio frames.
    /// </summary>
    long PositionFrames { get; }

    /// <summary>
    /// Reads interleaved float32 samples into <paramref name="destination"/> with zero steady-state allocations.
    /// </summary>
    /// <param name="destination">Target sample buffer receiving interleaved channel samples.</param>
    /// <returns>The number of audio frames written to <paramref name="destination"/>.</returns>
    int ReadInterleavedFloat(Span<float> destination);

    /// <summary>
    /// Moves the stream read cursor to the specified frame index.
    /// </summary>
    /// <param name="frameIndex">Zero-based target frame index.</param>
    void Seek(long frameIndex);
}
