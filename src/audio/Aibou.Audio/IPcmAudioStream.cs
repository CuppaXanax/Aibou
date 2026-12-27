namespace Aibou.Audio;

/// <summary>Submits interleaved PCM samples to a bounded, continuously scheduled audio output stream.</summary>
public interface IPcmAudioStream : IDisposable
{
    /// <summary>Gets the stream sample rate in samples per second.</summary>
    int SampleRate { get; }

    /// <summary>Gets the number of interleaved channels.</summary>
    int Channels { get; }

    /// <summary>Gets the number of queued interleaved sample values.</summary>
    int QueuedSamples { get; }

    /// <summary>Gets or sets the output gain scalar in the range <c>[0, 4]</c>.</summary>
    float Volume { get; set; }

    /// <summary>Submits samples, returning the number of accepted interleaved sample values.</summary>
    int SubmitSamples(ReadOnlySpan<float> interleaved);

    /// <summary>Submits signed 16-bit samples, returning accepted interleaved sample values.</summary>
    int SubmitSamples(ReadOnlySpan<short> interleaved);

    /// <summary>Stops queued audio and empties the stream.</summary>
    void Reset();
}
