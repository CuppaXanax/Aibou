namespace Aibou.Audio.Dsp;

/// <summary>
/// Implements a stereo Schroeder/Freeverb atmospheric reverberation effect using preallocated parallel
/// low-pass feedback comb filters and series all-pass diffusers with zero steady-state allocations.
/// </summary>
public sealed class SchroederReverbEffect : IAudioEffect
{
    private const int CombCount = 8;
    private const int AllPassCount = 4;
    private const int TotalLinesPerChannel = CombCount + AllPassCount;
    private const int StereoSpreadBaseSamples = 23;
    private const float ReferenceSampleRate = 44100.0f;
    private const float AllPassFeedback = 0.5f;
    private const float InputGain = 0.03f;
    private const float DenormalThreshold = 1e-20f;

    private static readonly int[] BaseCombLengths = [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617];
    private static readonly int[] BaseAllPassLengths = [556, 441, 341, 225];

    private readonly float[] _delayStorage;
    private readonly int[] _offsetsL = new int[TotalLinesPerChannel];
    private readonly int[] _offsetsR = new int[TotalLinesPerChannel];
    private readonly int[] _capacitiesL = new int[TotalLinesPerChannel];
    private readonly int[] _capacitiesR = new int[TotalLinesPerChannel];
    private readonly int[] _activeLengthsL = new int[TotalLinesPerChannel];
    private readonly int[] _activeLengthsR = new int[TotalLinesPerChannel];
    private readonly int[] _indicesL = new int[TotalLinesPerChannel];
    private readonly int[] _indicesR = new int[TotalLinesPerChannel];
    private readonly float[] _combFilterStoreL = new float[CombCount];
    private readonly float[] _combFilterStoreR = new float[CombCount];

    private float _roomSize;
    private float _damping;
    private float _wetMix;
    private float _stereoSpread;
    private int _configuredSampleRate;
    private float _configuredSpread = -1.0f;

    /// <inheritdoc />
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the virtual room size in <c>[0, 1]</c>, controlling reverb decay time.
    /// </summary>
    public float RoomSize
    {
        get => _roomSize;
        set => _roomSize = Math.Clamp(value, 0.0f, 1.0f);
    }

    /// <summary>
    /// Gets or sets the high-frequency damping factor in <c>[0, 1]</c>.
    /// </summary>
    public float Damping
    {
        get => _damping;
        set => _damping = Math.Clamp(value, 0.0f, 1.0f);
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
    /// Gets or sets the stereo decorrelation spread in <c>[0, 1]</c>.
    /// </summary>
    public float StereoSpread
    {
        get => _stereoSpread;
        set => _stereoSpread = Math.Clamp(value, 0.0f, 1.0f);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SchroederReverbEffect"/> class with preallocated delay lines.
    /// </summary>
    /// <param name="roomSize">Room size in <c>[0, 1]</c>.</param>
    /// <param name="damping">High-frequency damping in <c>[0, 1]</c>.</param>
    /// <param name="wetMix">Wet/dry mix in <c>[0, 1]</c>.</param>
    /// <param name="stereoSpread">Stereo spread in <c>[0, 1]</c>.</param>
    /// <param name="maxSampleRate">Maximum supported sample rate in Hertz for preallocated delay lines.</param>
    public SchroederReverbEffect(
        float roomSize = 0.5f,
        float damping = 0.5f,
        float wetMix = 0.33f,
        float stereoSpread = 1.0f,
        int maxSampleRate = 96000)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxSampleRate, 0);

        _roomSize = Math.Clamp(roomSize, 0.0f, 1.0f);
        _damping = Math.Clamp(damping, 0.0f, 1.0f);
        _wetMix = Math.Clamp(wetMix, 0.0f, 1.0f);
        _stereoSpread = Math.Clamp(stereoSpread, 0.0f, 1.0f);

        float maxScale = MathF.Max(1.0f, maxSampleRate / ReferenceSampleRate);
        int maxSpread = (int)MathF.Ceiling(StereoSpreadBaseSamples * maxScale);

        int cursor = 0;
        for (int i = 0; i < CombCount; i++)
        {
            int capL = Math.Max(8, (int)MathF.Ceiling(BaseCombLengths[i] * maxScale));
            int capR = capL + maxSpread;
            _offsetsL[i] = cursor;
            _capacitiesL[i] = capL;
            cursor += capL;
            _offsetsR[i] = cursor;
            _capacitiesR[i] = capR;
            cursor += capR;
        }

        for (int i = 0; i < AllPassCount; i++)
        {
            int slot = CombCount + i;
            int capL = Math.Max(8, (int)MathF.Ceiling(BaseAllPassLengths[i] * maxScale));
            int capR = capL + maxSpread;
            _offsetsL[slot] = cursor;
            _capacitiesL[slot] = capL;
            cursor += capL;
            _offsetsR[slot] = cursor;
            _capacitiesR[slot] = capR;
            cursor += capR;
        }

        _delayStorage = new float[cursor];
        ConfigureDelayLengths(48000);
    }

    /// <summary>
    /// Creates a lush, long-decay cathedral reverb preset.
    /// </summary>
    public static SchroederReverbEffect CreateCathedral() =>
        new(roomSize: 0.92f, damping: 0.25f, wetMix: 0.45f, stereoSpread: 1.0f);

    /// <summary>
    /// Creates a tight, intimate small-room reverb preset.
    /// </summary>
    public static SchroederReverbEffect CreateSmallRoom() =>
        new(roomSize: 0.35f, damping: 0.6f, wetMix: 0.22f, stereoSpread: 0.6f);

    /// <summary>
    /// Creates a bright, resonant cavern reverb preset.
    /// </summary>
    public static SchroederReverbEffect CreateCave() =>
        new(roomSize: 0.85f, damping: 0.15f, wetMix: 0.55f, stereoSpread: 1.0f);

    /// <inheritdoc />
    public void Process(Span<float> interleavedStereo, int sampleRate)
    {
        if (!Enabled || sampleRate <= 0 || interleavedStereo.Length < 2)
        {
            return;
        }

        if (_configuredSampleRate != sampleRate || _configuredSpread != _stereoSpread)
        {
            ConfigureDelayLengths(sampleRate);
        }

        float feedback = 0.7f + _roomSize * 0.28f;
        float damp1 = _damping * 0.4f;
        float damp2 = 1.0f - damp1;
        float wet = _wetMix;
        float dry = 1.0f - wet;

        float[] storage = _delayStorage;
        int sampleCount = interleavedStereo.Length & ~1;

        for (int i = 0; i < sampleCount; i += 2)
        {
            float inL = interleavedStereo[i];
            float inR = interleavedStereo[i + 1];
            float monoInput = (inL + inR) * InputGain;

            float accL = 0.0f;
            float accR = 0.0f;

            for (int c = 0; c < CombCount; c++)
            {
                int idxL = _indicesL[c];
                int posL = _offsetsL[c] + idxL;
                float outL = storage[posL];
                float storeL = outL * damp2 + _combFilterStoreL[c] * damp1;
                if (MathF.Abs(storeL) < DenormalThreshold)
                {
                    storeL = 0.0f;
                }

                _combFilterStoreL[c] = storeL;
                storage[posL] = monoInput + storeL * feedback;
                idxL++;
                if (idxL >= _activeLengthsL[c])
                {
                    idxL = 0;
                }

                _indicesL[c] = idxL;
                accL += outL;

                int idxR = _indicesR[c];
                int posR = _offsetsR[c] + idxR;
                float outR = storage[posR];
                float storeR = outR * damp2 + _combFilterStoreR[c] * damp1;
                if (MathF.Abs(storeR) < DenormalThreshold)
                {
                    storeR = 0.0f;
                }

                _combFilterStoreR[c] = storeR;
                storage[posR] = monoInput + storeR * feedback;
                idxR++;
                if (idxR >= _activeLengthsR[c])
                {
                    idxR = 0;
                }

                _indicesR[c] = idxR;
                accR += outR;
            }

            for (int a = 0; a < AllPassCount; a++)
            {
                int slot = CombCount + a;

                int idxL = _indicesL[slot];
                int posL = _offsetsL[slot] + idxL;
                float bufL = storage[posL];
                float nextL = -accL + bufL;
                storage[posL] = accL + bufL * AllPassFeedback;
                idxL++;
                if (idxL >= _activeLengthsL[slot])
                {
                    idxL = 0;
                }

                _indicesL[slot] = idxL;
                accL = nextL;

                int idxR = _indicesR[slot];
                int posR = _offsetsR[slot] + idxR;
                float bufR = storage[posR];
                float nextR = -accR + bufR;
                storage[posR] = accR + bufR * AllPassFeedback;
                idxR++;
                if (idxR >= _activeLengthsR[slot])
                {
                    idxR = 0;
                }

                _indicesR[slot] = idxR;
                accR = nextR;
            }

            interleavedStereo[i] = inL * dry + accL * wet;
            interleavedStereo[i + 1] = inR * dry + accR * wet;
        }
    }

    /// <inheritdoc />
    public void Reset()
    {
        Array.Clear(_delayStorage);
        Array.Clear(_indicesL);
        Array.Clear(_indicesR);
        Array.Clear(_combFilterStoreL);
        Array.Clear(_combFilterStoreR);
    }

    private void ConfigureDelayLengths(int sampleRate)
    {
        float scale = sampleRate / ReferenceSampleRate;
        int spreadSamples = (int)MathF.Round(StereoSpreadBaseSamples * scale * _stereoSpread);

        for (int i = 0; i < CombCount; i++)
        {
            int lenL = Math.Clamp((int)MathF.Round(BaseCombLengths[i] * scale), 4, _capacitiesL[i]);
            int lenR = Math.Clamp(lenL + spreadSamples, 4, _capacitiesR[i]);
            _activeLengthsL[i] = lenL;
            _activeLengthsR[i] = lenR;
            if (_indicesL[i] >= lenL)
            {
                _indicesL[i] = 0;
            }

            if (_indicesR[i] >= lenR)
            {
                _indicesR[i] = 0;
            }
        }

        for (int i = 0; i < AllPassCount; i++)
        {
            int slot = CombCount + i;
            int lenL = Math.Clamp((int)MathF.Round(BaseAllPassLengths[i] * scale), 4, _capacitiesL[slot]);
            int lenR = Math.Clamp(lenL + spreadSamples, 4, _capacitiesR[slot]);
            _activeLengthsL[slot] = lenL;
            _activeLengthsR[slot] = lenR;
            if (_indicesL[slot] >= lenL)
            {
                _indicesL[slot] = 0;
            }

            if (_indicesR[slot] >= lenR)
            {
                _indicesR[slot] = 0;
            }
        }

        _configuredSampleRate = sampleRate;
        _configuredSpread = _stereoSpread;
    }
}
