namespace Aibou.Cinematics.Animation;

/// <summary>Deterministic random-access sequence evaluator over captured property baselines.</summary>
public sealed class SequencePlayer
{
    private readonly SequencePlan _plan;
    private readonly SequenceFloatBinding[] _bindings;
    private readonly int[] _clipBindingIndices;
    private readonly float[] _baselines;
    private readonly float[] _values;
    private bool _hasTime;

    internal SequencePlayer(SequencePlan plan, SequenceFloatBinding[] bindings, int[] clipBindingIndices)
    {
        _plan = plan;
        _bindings = (SequenceFloatBinding[])bindings.Clone();
        _clipBindingIndices = clipBindingIndices;
        _baselines = new float[bindings.Length];
        _values = new float[bindings.Length];
        for (int i = 0; i < bindings.Length; i++)
        {
            _baselines[i] = bindings[i].Capture();
            if (!float.IsFinite(_baselines[i]))
            {
                throw new ArgumentException($"Binding '{bindings[i].Name}' captured a non-finite baseline.", nameof(bindings));
            }
        }
    }

    /// <summary>Gets the last sampled tick.</summary>
    public long CurrentTick { get; private set; }

    /// <summary>Samples state without firing events, making it safe for scrubbing and random-access rendering.</summary>
    public void Seek(long tick)
    {
        Sample(tick);
        CurrentTick = tick;
        _hasTime = true;
    }

    /// <summary>Samples state and fires events crossed in the forward interval (previous, tick].</summary>
    public void AdvanceTo(long tick, Action<string, int, float>? onEvent = null)
    {
        long previous = _hasTime ? CurrentTick : -1;
        Sample(tick);
        if (tick > previous && onEvent is not null)
        {
            ReadOnlySpan<SequenceEvent> events = _plan.Events;
            for (int i = 0; i < events.Length; i++)
            {
                if (events[i].Tick > previous && events[i].Tick <= tick)
                {
                    onEvent(events[i].Name, events[i].Tag, events[i].Payload);
                }
            }
        }

        CurrentTick = tick;
        _hasTime = true;
    }

    /// <summary>Restores captured initial values and clears the playback cursor.</summary>
    public void Reset()
    {
        for (int i = 0; i < _bindings.Length; i++)
        {
            _bindings[i].Apply(_baselines[i]);
        }

        CurrentTick = 0;
        _hasTime = false;
    }

    /// <summary>Samples the active camera shot, preserving <paramref name="fallback"/> when no shot is active.</summary>
    public CameraPose SampleCamera(long tick, CameraPose fallback)
    {
        CameraPose pose = fallback.Normalize();
        ReadOnlySpan<CameraSequenceClip> clips = _plan.CameraClips;
        for (int i = 0; i < clips.Length; i++)
        {
            CameraSequenceClip clip = clips[i];
            if (tick >= clip.Start && tick < clip.End)
            {
                float progress = (float)((double)(tick - clip.Start) / (clip.End - clip.Start));
                pose = clip.Rig.Evaluate(progress);
            }
        }

        return pose;
    }

    private void Sample(long tick)
    {
        Array.Copy(_baselines, _values, _baselines.Length);
        ReadOnlySpan<FloatSequenceClip> clips = _plan.FloatClips;
        long secondsDenominator = _plan.Rate.Numerator;
        long secondsNumerator = _plan.Rate.Denominator;
        for (int i = 0; i < clips.Length; i++)
        {
            FloatSequenceClip clip = clips[i];
            if (tick < clip.Start || tick >= clip.End || clip.Weight == 0f)
            {
                continue;
            }

            int bindingIndex = _clipBindingIndices[i];
            double elapsedSeconds = (double)(tick - clip.Start) * secondsNumerator / secondsDenominator;
            float value = clip.Curve.Evaluate((float)elapsedSeconds);
            float weight = clip.Weight;
            _values[bindingIndex] = clip.BlendMode switch
            {
                SequenceBlendMode.Override => _values[bindingIndex] + (value - _values[bindingIndex]) * weight,
                SequenceBlendMode.Additive => _values[bindingIndex] + (value - _baselines[bindingIndex]) * weight,
                _ => throw new InvalidOperationException("Unknown sequence blend mode.")
            };
        }

        for (int i = 0; i < _bindings.Length; i++)
        {
            _bindings[i].Apply(_values[i]);
        }
    }
}
