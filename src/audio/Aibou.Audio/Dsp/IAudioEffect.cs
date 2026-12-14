namespace Aibou.Audio.Dsp;

/// <summary>
/// Defines a real-time, zero-allocation digital signal processing effect operating in-place on interleaved stereo float32 audio.
/// </summary>
public interface IAudioEffect
{
    /// <summary>
    /// Gets or sets a value indicating whether this effect is active during audio processing.
    /// </summary>
    bool Enabled { get; set; }

    /// <summary>
    /// Processes interleaved stereo audio samples in-place with zero steady-state managed allocations.
    /// </summary>
    /// <param name="interleavedStereo">Interleaved left/right stereo samples (length must be even).</param>
    /// <param name="sampleRate">Audio sample rate in Hertz.</param>
    void Process(Span<float> interleavedStereo, int sampleRate);

    /// <summary>
    /// Resets internal filter state and delay lines to silence.
    /// </summary>
    void Reset();
}
