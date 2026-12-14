namespace Aibou.Audio.Music;

/// <summary>
/// Tracks a sample-accurate musical timeline (samples, seconds, beats, bars, and beat phase) and
/// dispatches zero-allocation beat and bar notifications as audio samples advance.
/// </summary>
public sealed class MusicClock
{
    private double _bpm;
    private int _beatsPerBar;
    private double _totalBeats;

    /// <summary>
    /// Gets the audio sample rate in Hertz.
    /// </summary>
    public int SampleRate { get; }

    /// <summary>
    /// Gets or sets the tempo in beats per minute, clamped to <c>[1, 960]</c>.
    /// </summary>
    public double Bpm
    {
        get => _bpm;
        set => _bpm = Math.Clamp(value, 1.0, 960.0);
    }

    /// <summary>
    /// Gets or sets the number of beats per musical bar, clamped to <c>[1, 64]</c>.
    /// </summary>
    public int BeatsPerBar
    {
        get => _beatsPerBar;
        set => _beatsPerBar = Math.Clamp(value, 1, 64);
    }

    /// <summary>
    /// Gets the total number of elapsed audio samples since clock start or reset.
    /// </summary>
    public long CurrentSample { get; private set; }

    /// <summary>
    /// Gets the elapsed musical timeline time in seconds.
    /// </summary>
    public double CurrentSeconds => (double)CurrentSample / SampleRate;

    /// <summary>
    /// Gets the zero-based index of the current musical beat.
    /// </summary>
    public long CurrentBeat { get; private set; }

    /// <summary>
    /// Gets the zero-based index of the current musical bar.
    /// </summary>
    public long CurrentBar => CurrentBeat / _beatsPerBar;

    /// <summary>
    /// Gets the zero-based beat offset within the current bar in <c>[0, BeatsPerBar - 1]</c>.
    /// </summary>
    public int BeatInBar => (int)(CurrentBeat % _beatsPerBar);

    /// <summary>
    /// Gets the normalized fractional phase within the current beat in <c>[0, 1)</c>.
    /// </summary>
    public double BeatPhase { get; private set; }

    /// <summary>
    /// Gets the number of audio samples per beat at the current tempo.
    /// </summary>
    public double SamplesPerBeat => SampleRate * 60.0 / _bpm;

    /// <summary>
    /// Gets the remaining time in seconds until the next beat boundary.
    /// </summary>
    public double TimeToNextBeatSeconds => (1.0 - BeatPhase) * (60.0 / _bpm);

    /// <summary>
    /// Gets the remaining time in seconds until the next bar downbeat boundary.
    /// </summary>
    public double TimeToNextBarSeconds => ((_beatsPerBar - BeatInBar) - BeatPhase) * (60.0 / _bpm);

    /// <summary>
    /// Raised with zero managed allocations whenever the clock crosses a beat boundary.
    /// Parameter is the new zero-based beat index.
    /// </summary>
    public event Action<long>? OnBeat;

    /// <summary>
    /// Raised with zero managed allocations whenever the clock crosses a bar boundary.
    /// Parameter is the new zero-based bar index.
    /// </summary>
    public event Action<long>? OnBar;

    /// <summary>
    /// Initializes a new instance of the <see cref="MusicClock"/> class.
    /// </summary>
    /// <param name="sampleRate">Audio sample rate in Hertz.</param>
    /// <param name="bpm">Initial tempo in beats per minute.</param>
    /// <param name="beatsPerBar">Number of beats per bar.</param>
    public MusicClock(int sampleRate = 48000, double bpm = 120.0, int beatsPerBar = 4)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(sampleRate, 0);

        SampleRate = sampleRate;
        _bpm = Math.Clamp(bpm, 1.0, 960.0);
        _beatsPerBar = Math.Clamp(beatsPerBar, 1, 64);
    }

    /// <summary>
    /// Advances the clock by <paramref name="sampleCount"/> audio samples, firing <see cref="OnBeat"/> and
    /// <see cref="OnBar"/> callbacks for every crossed boundary with zero steady-state allocations.
    /// </summary>
    /// <param name="sampleCount">Number of audio sample frames elapsed.</param>
    public void AdvanceSamples(long sampleCount)
    {
        if (sampleCount <= 0)
        {
            return;
        }

        long previousBeat = CurrentBeat;
        CurrentSample += sampleCount;
        _totalBeats += sampleCount * _bpm / (SampleRate * 60.0);

        long newBeat = (long)Math.Floor(_totalBeats);
        double phase = _totalBeats - newBeat;
        if (phase < 0.0)
        {
            phase = 0.0;
        }
        else if (phase >= 1.0)
        {
            newBeat++;
            phase = 0.0;
        }

        CurrentBeat = newBeat;
        BeatPhase = phase;

        if (newBeat > previousBeat)
        {
            Action<long>? beatHandler = OnBeat;
            Action<long>? barHandler = OnBar;
            int beatsPerBar = _beatsPerBar;

            for (long beat = previousBeat + 1; beat <= newBeat; beat++)
            {
                beatHandler?.Invoke(beat);
                if (beat % beatsPerBar == 0)
                {
                    barHandler?.Invoke(beat / beatsPerBar);
                }
            }
        }
    }

    /// <summary>
    /// Resets the clock back to sample <c>0</c>, beat <c>0</c>, and bar <c>0</c>.
    /// </summary>
    public void Reset()
    {
        CurrentSample = 0;
        CurrentBeat = 0;
        BeatPhase = 0.0;
        _totalBeats = 0.0;
    }
}
