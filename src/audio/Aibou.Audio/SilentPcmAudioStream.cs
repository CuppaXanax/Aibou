namespace Aibou.Audio;

internal sealed class SilentPcmAudioStream : IPcmAudioStream
{
    private readonly int _capacity;
    private int _queuedSamples;
    private bool _disposed;

    public int SampleRate { get; }
    public int Channels { get; }
    public int QueuedSamples => _queuedSamples;
    private float _volume = 1f;
    public float Volume
    {
        get => _volume;
        set => _volume = Math.Clamp(value, 0f, 4f);
    }

    public SilentPcmAudioStream(int sampleRate, int channels, int bufferSamples)
    {
        if (sampleRate <= 0 || channels <= 0 || bufferSamples < channels)
        {
            throw new ArgumentOutOfRangeException(nameof(bufferSamples));
        }

        SampleRate = sampleRate;
        Channels = channels;
        _capacity = bufferSamples - bufferSamples % channels;
    }

    public int SubmitSamples(ReadOnlySpan<float> interleaved) => Submit(interleaved.Length);
    public int SubmitSamples(ReadOnlySpan<short> interleaved) => Submit(interleaved.Length);

    private int Submit(int count)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int available = _capacity - _queuedSamples;
        int accepted = Math.Min(count - count % Channels, available - available % Channels);
        _queuedSamples += accepted;
        return accepted;
    }

    public void Reset()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _queuedSamples = 0;
    }

    public void Dispose()
    {
        _disposed = true;
        _queuedSamples = 0;
    }
}
