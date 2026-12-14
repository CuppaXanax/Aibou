namespace Aibou.Audio.Dialogue;

/// <summary>
/// Real-time, zero-allocation attack/release RMS envelope follower that extracts smoothed voice energy
/// (<see cref="Level"/>) and lip-sync mouth openness (<see cref="MouthOpen"/>) for character blendshape animation.
/// </summary>
public sealed class VoiceEnvelopeFollower
{
    private float _attackSeconds;
    private float _releaseSeconds;
    private float _noiseFloor;
    private float _gain;

    /// <summary>
    /// Gets or sets the envelope attack time constant in seconds, clamped to <c>[0.0005, 1.0]</c>.
    /// </summary>
    public float AttackSeconds
    {
        get => _attackSeconds;
        set => _attackSeconds = Math.Clamp(value, 0.0005f, 1.0f);
    }

    /// <summary>
    /// Gets or sets the envelope release time constant in seconds, clamped to <c>[0.005, 2.0]</c>.
    /// </summary>
    public float ReleaseSeconds
    {
        get => _releaseSeconds;
        set => _releaseSeconds = Math.Clamp(value, 0.005f, 2.0f);
    }

    /// <summary>
    /// Gets or sets the linear noise floor below which mouth openness remains closed, clamped to <c>[0, 0.5]</c>.
    /// </summary>
    public float NoiseFloor
    {
        get => _noiseFloor;
        set => _noiseFloor = Math.Clamp(value, 0.0f, 0.5f);
    }

    /// <summary>
    /// Gets or sets the sensitivity multiplier mapping RMS level above <see cref="NoiseFloor"/> to <see cref="MouthOpen"/>.
    /// </summary>
    public float Gain
    {
        get => _gain;
        set => _gain = Math.Clamp(value, 0.1f, 20.0f);
    }

    /// <summary>
    /// Gets the smoothed normalized voice RMS level in <c>[0, 1]</c>.
    /// </summary>
    public float Level { get; private set; }

    /// <summary>
    /// Gets the smoothed lip-sync mouth openness weight in <c>[0, 1]</c> suitable for driving character mouth blendshapes.
    /// </summary>
    public float MouthOpen { get; private set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="VoiceEnvelopeFollower"/> class.
    /// </summary>
    /// <param name="attackSeconds">Attack time constant in seconds.</param>
    /// <param name="releaseSeconds">Release time constant in seconds.</param>
    /// <param name="noiseFloor">Linear noise gate threshold.</param>
    /// <param name="gain">Sensitivity gain for mouth openness mapping.</param>
    public VoiceEnvelopeFollower(
        float attackSeconds = 0.01f,
        float releaseSeconds = 0.08f,
        float noiseFloor = 0.01f,
        float gain = 4.0f)
    {
        _attackSeconds = Math.Clamp(attackSeconds, 0.0005f, 1.0f);
        _releaseSeconds = Math.Clamp(releaseSeconds, 0.005f, 2.0f);
        _noiseFloor = Math.Clamp(noiseFloor, 0.0f, 0.5f);
        _gain = Math.Clamp(gain, 0.1f, 20.0f);
    }

    /// <summary>
    /// Processes a block of voice audio samples with zero managed allocations and returns the updated <see cref="MouthOpen"/> value.
    /// </summary>
    /// <param name="samples">Mono or interleaved stereo voice samples.</param>
    /// <param name="sampleRate">Audio sample rate in Hertz.</param>
    /// <returns>The updated smoothed <see cref="MouthOpen"/> value in <c>[0, 1]</c>.</returns>
    public float Process(ReadOnlySpan<float> samples, int sampleRate)
    {
        if (samples.IsEmpty || sampleRate <= 0)
        {
            return MouthOpen;
        }

        double sumSq = 0.0;
        for (int i = 0; i < samples.Length; i++)
        {
            float s = samples[i];
            sumSq += s * s;
        }

        float rms = Math.Clamp(MathF.Sqrt((float)(sumSq / samples.Length)), 0.0f, 1.0f);
        float dt = samples.Length / (float)sampleRate;
        UpdateEnvelope(rms, dt);
        return MouthOpen;
    }

    /// <summary>
    /// Processes a single audio sample with zero managed allocations and returns the updated <see cref="MouthOpen"/> value.
    /// </summary>
    /// <param name="sample">Single normalized audio sample.</param>
    /// <param name="sampleRate">Audio sample rate in Hertz.</param>
    /// <returns>The updated smoothed <see cref="MouthOpen"/> value in <c>[0, 1]</c>.</returns>
    public float ProcessSample(float sample, int sampleRate)
    {
        if (sampleRate <= 0)
        {
            return MouthOpen;
        }

        float magnitude = Math.Clamp(MathF.Abs(sample), 0.0f, 1.0f);
        UpdateEnvelope(magnitude, 1.0f / sampleRate);
        return MouthOpen;
    }

    /// <summary>
    /// Resets both <see cref="Level"/> and <see cref="MouthOpen"/> to zero.
    /// </summary>
    public void Reset()
    {
        Level = 0.0f;
        MouthOpen = 0.0f;
    }

    internal void DecaySilence(float deltaSeconds)
    {
        if (deltaSeconds <= 0.0f)
        {
            return;
        }

        UpdateEnvelope(0.0f, deltaSeconds);
    }

    private void UpdateEnvelope(float targetLevel, float deltaSeconds)
    {
        float timeConstant = targetLevel > Level ? _attackSeconds : _releaseSeconds;
        float coeff = 1.0f - MathF.Exp(-deltaSeconds / timeConstant);
        float nextLevel = Level + (targetLevel - Level) * coeff;
        if (nextLevel < 1e-6f)
        {
            nextLevel = 0.0f;
        }

        Level = Math.Clamp(nextLevel, 0.0f, 1.0f);

        float gated = MathF.Max(0.0f, Level - _noiseFloor);
        float targetMouth = Math.Clamp(gated * _gain, 0.0f, 1.0f);
        float mouthCoeff = 1.0f - MathF.Exp(-deltaSeconds / (targetMouth > MouthOpen ? _attackSeconds : _releaseSeconds));
        float nextMouth = MouthOpen + (targetMouth - MouthOpen) * mouthCoeff;
        if (nextMouth < 1e-6f)
        {
            nextMouth = 0.0f;
        }

        MouthOpen = Math.Clamp(nextMouth, 0.0f, 1.0f);
    }
}
