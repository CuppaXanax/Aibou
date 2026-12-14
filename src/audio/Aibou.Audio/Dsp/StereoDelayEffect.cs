namespace Aibou.Audio.Dsp;

/// <summary>
/// Implements a preallocated stereo and ping-pong delay line effect with zero steady-state allocations.
/// </summary>
public sealed class StereoDelayEffect : IAudioEffect
{
    private readonly float[] _leftBuffer;
    private readonly float[] _rightBuffer;
    private readonly float _maxDelaySeconds;
    private float _delaySeconds;
    private float _feedback;
    private float _wetMix;
    private int _writeIndex;

    /// <inheritdoc />
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the delay time in seconds, clamped to <c>[0.001, MaxDelaySeconds]</c>.
    /// </summary>
    public float DelaySeconds
    {
        get => _delaySeconds;
        set => _delaySeconds = Math.Clamp(value, 0.001f, _maxDelaySeconds);
    }

    /// <summary>
    /// Gets or sets the feedback gain in <c>[0, 0.95]</c>.
    /// </summary>
    public float Feedback
    {
        get => _feedback;
        set => _feedback = Math.Clamp(value, 0.0f, 0.95f);
    }

    /// <summary>
    /// Gets or sets the wet/dry mix ratio in <c>[0, 1]</c>.
    /// </summary>
    public float WetMix
    {
        get => _wetMix;
        set => _wetMix = Math.Clamp(value, 0.0f, 1.0f);
    }

    /// <summary>
    /// Gets or sets a value indicating whether feedback crosses between left and right channels (ping-pong echo).
    /// </summary>
    public bool PingPong { get; set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="StereoDelayEffect"/> class.
    /// </summary>
    /// <param name="delaySeconds">Initial delay time in seconds.</param>
    /// <param name="feedback">Feedback gain in <c>[0, 0.95]</c>.</param>
    /// <param name="wetMix">Wet/dry mix ratio in <c>[0, 1]</c>.</param>
    /// <param name="pingPong">Whether to cross-feed left and right channels.</param>
    /// <param name="maxDelaySeconds">Maximum supported delay duration in seconds for preallocated buffers.</param>
    /// <param name="maxSampleRate">Maximum supported sample rate in Hertz for preallocated buffers.</param>
    public StereoDelayEffect(
        float delaySeconds = 0.25f,
        float feedback = 0.35f,
        float wetMix = 0.35f,
        bool pingPong = false,
        float maxDelaySeconds = 2.0f,
        int maxSampleRate = 96000)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxDelaySeconds, 0.0f);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxSampleRate, 0);

        _maxDelaySeconds = maxDelaySeconds;
        _delaySeconds = Math.Clamp(delaySeconds, 0.001f, maxDelaySeconds);
        _feedback = Math.Clamp(feedback, 0.0f, 0.95f);
        _wetMix = Math.Clamp(wetMix, 0.0f, 1.0f);
        PingPong = pingPong;

        int bufferLength = Math.Max(16, (int)MathF.Ceiling(maxDelaySeconds * maxSampleRate) + 1);
        _leftBuffer = new float[bufferLength];
        _rightBuffer = new float[bufferLength];
    }

    /// <inheritdoc />
    public void Process(Span<float> interleavedStereo, int sampleRate)
    {
        if (!Enabled || sampleRate <= 0 || interleavedStereo.Length < 2)
        {
            return;
        }

        int bufferLength = _leftBuffer.Length;
        int delaySamples = Math.Clamp((int)MathF.Round(_delaySeconds * sampleRate), 1, bufferLength - 1);
        float feedback = _feedback;
        float wet = _wetMix;
        float dry = 1.0f - wet;
        bool pingPong = PingPong;
        int writeIdx = _writeIndex;

        float[] leftBuf = _leftBuffer;
        float[] rightBuf = _rightBuffer;

        int sampleCount = interleavedStereo.Length & ~1;
        for (int i = 0; i < sampleCount; i += 2)
        {
            int readIdx = writeIdx - delaySamples;
            if (readIdx < 0)
            {
                readIdx += bufferLength;
            }

            float inL = interleavedStereo[i];
            float inR = interleavedStereo[i + 1];
            float delayedL = leftBuf[readIdx];
            float delayedR = rightBuf[readIdx];

            if (pingPong)
            {
                leftBuf[writeIdx] = inL + delayedR * feedback;
                rightBuf[writeIdx] = inR + delayedL * feedback;
            }
            else
            {
                leftBuf[writeIdx] = inL + delayedL * feedback;
                rightBuf[writeIdx] = inR + delayedR * feedback;
            }

            interleavedStereo[i] = inL * dry + delayedL * wet;
            interleavedStereo[i + 1] = inR * dry + delayedR * wet;

            writeIdx++;
            if (writeIdx >= bufferLength)
            {
                writeIdx = 0;
            }
        }

        _writeIndex = writeIdx;
    }

    /// <inheritdoc />
    public void Reset()
    {
        Array.Clear(_leftBuffer);
        Array.Clear(_rightBuffer);
        _writeIndex = 0;
    }
}
