namespace Aibou.Audio.Dsp;

/// <summary>
/// Implements a stereo second-order IIR biquad filter supporting low-pass, high-pass, band-pass, low-shelf,
/// and high-shelf modes using standard Audio EQ Cookbook coefficients with zero steady-state allocations.
/// </summary>
public sealed class BiquadFilterEffect : IAudioEffect
{
    private const float DenormalThreshold = 1e-20f;

    private BiquadFilterMode _mode;
    private float _cutoffHz;
    private float _q;
    private float _gainDb;
    private int _lastSampleRate;
    private bool _dirty = true;

    private float _b0 = 1.0f;
    private float _b1;
    private float _b2;
    private float _a1;
    private float _a2;

    private float _z1L;
    private float _z2L;
    private float _z1R;
    private float _z2R;

    /// <inheritdoc />
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the filter response mode.
    /// </summary>
    public BiquadFilterMode Mode
    {
        get => _mode;
        set
        {
            if (_mode != value)
            {
                _mode = value;
                _dirty = true;
            }
        }
    }

    /// <summary>
    /// Gets or sets the cutoff or center frequency in Hertz, clamped to <c>[20, 22000]</c>.
    /// </summary>
    public float CutoffHz
    {
        get => _cutoffHz;
        set
        {
            float clamped = Math.Clamp(value, 20.0f, 22000.0f);
            if (_cutoffHz != clamped)
            {
                _cutoffHz = clamped;
                _dirty = true;
            }
        }
    }

    /// <summary>
    /// Gets or sets the filter quality factor (resonance), clamped to <c>[0.05, 20]</c>.
    /// </summary>
    public float Q
    {
        get => _q;
        set
        {
            float clamped = Math.Clamp(value, 0.05f, 20.0f);
            if (_q != clamped)
            {
                _q = clamped;
                _dirty = true;
            }
        }
    }

    /// <summary>
    /// Gets or sets the shelf boost or cut in decibels for <see cref="BiquadFilterMode.LowShelf"/> and
    /// <see cref="BiquadFilterMode.HighShelf"/> modes, clamped to <c>[-40, 40]</c>.
    /// </summary>
    public float GainDb
    {
        get => _gainDb;
        set
        {
            float clamped = Math.Clamp(value, -40.0f, 40.0f);
            if (_gainDb != clamped)
            {
                _gainDb = clamped;
                _dirty = true;
            }
        }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BiquadFilterEffect"/> class.
    /// </summary>
    /// <param name="mode">Initial filter mode.</param>
    /// <param name="cutoffHz">Initial cutoff or center frequency in Hertz.</param>
    /// <param name="q">Initial quality factor (default Butterworth <c>0.7071</c>).</param>
    /// <param name="gainDb">Initial shelf gain in decibels.</param>
    public BiquadFilterEffect(
        BiquadFilterMode mode = BiquadFilterMode.LowPass,
        float cutoffHz = 1000.0f,
        float q = 0.70710678f,
        float gainDb = 0.0f)
    {
        _mode = mode;
        _cutoffHz = Math.Clamp(cutoffHz, 20.0f, 22000.0f);
        _q = Math.Clamp(q, 0.05f, 20.0f);
        _gainDb = Math.Clamp(gainDb, -40.0f, 40.0f);
    }

    /// <inheritdoc />
    public void Process(Span<float> interleavedStereo, int sampleRate)
    {
        if (!Enabled || sampleRate <= 0 || interleavedStereo.Length < 2)
        {
            return;
        }

        if (_dirty || _lastSampleRate != sampleRate)
        {
            RecalculateCoefficients(sampleRate);
        }

        float b0 = _b0;
        float b1 = _b1;
        float b2 = _b2;
        float a1 = _a1;
        float a2 = _a2;

        float z1L = _z1L;
        float z2L = _z2L;
        float z1R = _z1R;
        float z2R = _z2R;

        int sampleCount = interleavedStereo.Length & ~1;
        for (int i = 0; i < sampleCount; i += 2)
        {
            float xL = interleavedStereo[i];
            float yL = b0 * xL + z1L;
            z1L = b1 * xL - a1 * yL + z2L;
            z2L = b2 * xL - a2 * yL;
            interleavedStereo[i] = yL;

            float xR = interleavedStereo[i + 1];
            float yR = b0 * xR + z1R;
            z1R = b1 * xR - a1 * yR + z2R;
            z2R = b2 * xR - a2 * yR;
            interleavedStereo[i + 1] = yR;
        }

        _z1L = MathF.Abs(z1L) < DenormalThreshold ? 0.0f : z1L;
        _z2L = MathF.Abs(z2L) < DenormalThreshold ? 0.0f : z2L;
        _z1R = MathF.Abs(z1R) < DenormalThreshold ? 0.0f : z1R;
        _z2R = MathF.Abs(z2R) < DenormalThreshold ? 0.0f : z2R;
    }

    /// <inheritdoc />
    public void Reset()
    {
        _z1L = 0.0f;
        _z2L = 0.0f;
        _z1R = 0.0f;
        _z2R = 0.0f;
    }

    private void RecalculateCoefficients(int sampleRate)
    {
        float nyquistLimit = sampleRate * 0.49f;
        float freq = Math.Clamp(_cutoffHz, 20.0f, MathF.Max(20.0f, nyquistLimit));
        float omega = 2.0f * MathF.PI * freq / sampleRate;
        float sinW = MathF.Sin(omega);
        float cosW = MathF.Cos(omega);
        float alpha = sinW / (2.0f * _q);

        float b0;
        float b1;
        float b2;
        float a0;
        float a1;
        float a2;

        switch (_mode)
        {
            case BiquadFilterMode.HighPass:
                b0 = (1.0f + cosW) * 0.5f;
                b1 = -(1.0f + cosW);
                b2 = (1.0f + cosW) * 0.5f;
                a0 = 1.0f + alpha;
                a1 = -2.0f * cosW;
                a2 = 1.0f - alpha;
                break;

            case BiquadFilterMode.BandPass:
                b0 = alpha;
                b1 = 0.0f;
                b2 = -alpha;
                a0 = 1.0f + alpha;
                a1 = -2.0f * cosW;
                a2 = 1.0f - alpha;
                break;

            case BiquadFilterMode.LowShelf:
            {
                float amp = MathF.Pow(10.0f, _gainDb / 40.0f);
                float twoSqrtAmpAlpha = 2.0f * MathF.Sqrt(amp) * alpha;
                b0 = amp * ((amp + 1.0f) - (amp - 1.0f) * cosW + twoSqrtAmpAlpha);
                b1 = 2.0f * amp * ((amp - 1.0f) - (amp + 1.0f) * cosW);
                b2 = amp * ((amp + 1.0f) - (amp - 1.0f) * cosW - twoSqrtAmpAlpha);
                a0 = (amp + 1.0f) + (amp - 1.0f) * cosW + twoSqrtAmpAlpha;
                a1 = -2.0f * ((amp - 1.0f) + (amp + 1.0f) * cosW);
                a2 = (amp + 1.0f) + (amp - 1.0f) * cosW - twoSqrtAmpAlpha;
                break;
            }

            case BiquadFilterMode.HighShelf:
            {
                float amp = MathF.Pow(10.0f, _gainDb / 40.0f);
                float twoSqrtAmpAlpha = 2.0f * MathF.Sqrt(amp) * alpha;
                b0 = amp * ((amp + 1.0f) + (amp - 1.0f) * cosW + twoSqrtAmpAlpha);
                b1 = -2.0f * amp * ((amp - 1.0f) + (amp + 1.0f) * cosW);
                b2 = amp * ((amp + 1.0f) + (amp - 1.0f) * cosW - twoSqrtAmpAlpha);
                a0 = (amp + 1.0f) - (amp - 1.0f) * cosW + twoSqrtAmpAlpha;
                a1 = 2.0f * ((amp - 1.0f) - (amp + 1.0f) * cosW);
                a2 = (amp + 1.0f) - (amp - 1.0f) * cosW - twoSqrtAmpAlpha;
                break;
            }

            case BiquadFilterMode.LowPass:
            default:
                b0 = (1.0f - cosW) * 0.5f;
                b1 = 1.0f - cosW;
                b2 = (1.0f - cosW) * 0.5f;
                a0 = 1.0f + alpha;
                a1 = -2.0f * cosW;
                a2 = 1.0f - alpha;
                break;
        }

        float invA0 = 1.0f / a0;
        _b0 = b0 * invA0;
        _b1 = b1 * invA0;
        _b2 = b2 * invA0;
        _a1 = a1 * invA0;
        _a2 = a2 * invA0;
        _lastSampleRate = sampleRate;
        _dirty = false;
    }
}
