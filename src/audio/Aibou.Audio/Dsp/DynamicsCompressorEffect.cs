namespace Aibou.Audio.Dsp;

/// <summary>
/// Implements a stereo-linked feed-forward dynamics compressor with configurable threshold, ratio,
/// attack/release envelope timing, and makeup gain at zero steady-state allocations.
/// </summary>
public sealed class DynamicsCompressorEffect : IAudioEffect
{
    private const float MinLevelLinear = 1e-6f;

    private float _thresholdDb;
    private float _ratio;
    private float _attackSeconds;
    private float _releaseSeconds;
    private float _makeupGainDb;
    private float _envelopeReductionDb;

    /// <inheritdoc />
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the compression threshold in decibels, clamped to <c>[-60, 0]</c>.
    /// </summary>
    public float ThresholdDb
    {
        get => _thresholdDb;
        set => _thresholdDb = Math.Clamp(value, -60.0f, 0.0f);
    }

    /// <summary>
    /// Gets or sets the compression ratio (e.g., <c>4.0</c> for 4:1), clamped to <c>[1, 20]</c>.
    /// </summary>
    public float Ratio
    {
        get => _ratio;
        set => _ratio = Math.Clamp(value, 1.0f, 20.0f);
    }

    /// <summary>
    /// Gets or sets the attack time constant in seconds, clamped to <c>[0.0001, 1.0]</c>.
    /// </summary>
    public float AttackSeconds
    {
        get => _attackSeconds;
        set => _attackSeconds = Math.Clamp(value, 0.0001f, 1.0f);
    }

    /// <summary>
    /// Gets or sets the release time constant in seconds, clamped to <c>[0.005, 5.0]</c>.
    /// </summary>
    public float ReleaseSeconds
    {
        get => _releaseSeconds;
        set => _releaseSeconds = Math.Clamp(value, 0.005f, 5.0f);
    }

    /// <summary>
    /// Gets or sets the output makeup gain in decibels, clamped to <c>[-24, 24]</c>.
    /// </summary>
    public float MakeupGainDb
    {
        get => _makeupGainDb;
        set => _makeupGainDb = Math.Clamp(value, -24.0f, 24.0f);
    }

    /// <summary>
    /// Gets the most recently applied gain reduction in decibels (non-negative).
    /// </summary>
    public float CurrentGainReductionDb => _envelopeReductionDb;

    /// <summary>
    /// Initializes a new instance of the <see cref="DynamicsCompressorEffect"/> class.
    /// </summary>
    /// <param name="thresholdDb">Threshold in decibels.</param>
    /// <param name="ratio">Compression ratio.</param>
    /// <param name="attackSeconds">Attack time in seconds.</param>
    /// <param name="releaseSeconds">Release time in seconds.</param>
    /// <param name="makeupGainDb">Output makeup gain in decibels.</param>
    public DynamicsCompressorEffect(
        float thresholdDb = -12.0f,
        float ratio = 4.0f,
        float attackSeconds = 0.005f,
        float releaseSeconds = 0.1f,
        float makeupGainDb = 0.0f)
    {
        _thresholdDb = Math.Clamp(thresholdDb, -60.0f, 0.0f);
        _ratio = Math.Clamp(ratio, 1.0f, 20.0f);
        _attackSeconds = Math.Clamp(attackSeconds, 0.0001f, 1.0f);
        _releaseSeconds = Math.Clamp(releaseSeconds, 0.005f, 5.0f);
        _makeupGainDb = Math.Clamp(makeupGainDb, -24.0f, 24.0f);
    }

    /// <inheritdoc />
    public void Process(Span<float> interleavedStereo, int sampleRate)
    {
        if (!Enabled || sampleRate <= 0 || interleavedStereo.Length < 2)
        {
            return;
        }

        float thresholdDb = _thresholdDb;
        float slope = 1.0f - (1.0f / _ratio);
        float attackCoeff = MathF.Exp(-1.0f / (_attackSeconds * sampleRate));
        float releaseCoeff = MathF.Exp(-1.0f / (_releaseSeconds * sampleRate));
        float makeupGainDb = _makeupGainDb;
        float envDb = _envelopeReductionDb;

        int sampleCount = interleavedStereo.Length & ~1;
        for (int i = 0; i < sampleCount; i += 2)
        {
            float inL = interleavedStereo[i];
            float inR = interleavedStereo[i + 1];
            float peak = MathF.Max(MathF.Abs(inL), MathF.Abs(inR));

            float inDb = 20.0f * MathF.Log10(MathF.Max(peak, MinLevelLinear));
            float overDb = inDb - thresholdDb;
            float targetReductionDb = overDb > 0.0f ? overDb * slope : 0.0f;

            float coeff = targetReductionDb > envDb ? attackCoeff : releaseCoeff;
            envDb = coeff * envDb + (1.0f - coeff) * targetReductionDb;

            float totalGainLinear = MathF.Pow(10.0f, (makeupGainDb - envDb) * 0.05f);
            interleavedStereo[i] = inL * totalGainLinear;
            interleavedStereo[i + 1] = inR * totalGainLinear;
        }

        _envelopeReductionDb = envDb;
    }

    /// <inheritdoc />
    public void Reset()
    {
        _envelopeReductionDb = 0.0f;
    }
}
