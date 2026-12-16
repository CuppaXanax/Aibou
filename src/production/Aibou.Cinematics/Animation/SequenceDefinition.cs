using Aibou.Animation.Curves;
using Aibou.Core.Time;

namespace Aibou.Cinematics.Animation;

/// <summary>Mutable authoring model for a rational-rate sequence.</summary>
public sealed class SequenceDefinition
{
    private readonly List<FloatClipDefinition> _floatClips = [];
    private readonly List<TimelineClipDefinition> _timelineClips = [];
    private readonly List<EventDefinition> _events = [];
    private readonly List<CameraClipDefinition> _cameraClips = [];
    private readonly List<NestedSequenceDefinition> _nested = [];
    private int _order;

    /// <summary>Creates a sequence with a positive duration expressed in ticks at <paramref name="rate"/>.</summary>
    public SequenceDefinition(FrameRate rate, long durationTicks)
    {
        if (rate.Numerator == 0)
        {
            throw new ArgumentException("Sequence rate must be initialized.", nameof(rate));
        }
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(durationTicks);
        Rate = rate;
        DurationTicks = durationTicks;
    }

    /// <summary>Gets the sequence tick rate.</summary>
    public FrameRate Rate { get; }

    /// <summary>Gets the sequence duration in ticks.</summary>
    public long DurationTicks { get; }

    /// <summary>Adds a scalar animation clip. Its curve time is seconds since the clip begins.</summary>
    public SequenceDefinition AddFloatClip(
        string binding,
        long startTick,
        long durationTicks,
        FloatCurve curve,
        int priority = 0,
        SequenceBlendMode blendMode = SequenceBlendMode.Override,
        float weight = 1f,
        SequenceClipTiming timing = default(SequenceClipTiming))
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(binding);
        ArgumentNullException.ThrowIfNull(curve);
        ValidateRange(startTick, durationTicks);
        if (!float.IsFinite(weight) || weight is < 0f or > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(weight), "Weight must be finite and in [0, 1].");
        }
        if (!Enum.IsDefined(blendMode))
        {
            throw new ArgumentOutOfRangeException(nameof(blendMode));
        }

        _floatClips.Add(new(binding, startTick, durationTicks, curve, priority, blendMode, weight,
            default(SequenceClipTiming).Equals(timing) ? new SequenceClipTiming(0f, 1f) : timing, _order++));
        return this;
    }

    /// <summary>Adds a typed clip backed by the animation package's indexed timeline player.</summary>
    public SequenceDefinition AddTimelineClip(
        long startTick,
        long durationTicks,
        AnimationTimeline timeline,
        SequenceTrackBinding[] tracks,
        int priority = 0,
        SequenceClipTiming timing = default(SequenceClipTiming))
    {
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(tracks);
        ValidateRange(startTick, durationTicks);
        if (tracks.Length == 0)
        {
            throw new ArgumentException("At least one timeline track mapping is required.", nameof(tracks));
        }
        if (timeline.CueCount != 0)
        {
            throw new ArgumentException("Use SequenceDefinition.AddEvent for sequence events; timeline clips may contain tracks only.", nameof(timeline));
        }

        var copy = (SequenceTrackBinding[])tracks.Clone();
        for (int i = 0; i < copy.Length; i++)
        {
            ArgumentNullException.ThrowIfNull(copy[i]);
            for (int j = 0; j < i; j++)
            {
                if (string.Equals(copy[i].Binding, copy[j].Binding, StringComparison.Ordinal))
                {
                    throw new ArgumentException($"Duplicate target binding '{copy[i].Binding}' in one timeline clip.", nameof(tracks));
                }
            }
        }

        _timelineClips.Add(new(startTick, durationTicks, timeline, copy,
            default(SequenceClipTiming).Equals(timing) ? new SequenceClipTiming(0f, 1f) : timing, priority, _order++));
        return this;
    }

    /// <summary>Adds an event at an exact sequence tick boundary.</summary>
    public SequenceDefinition AddEvent(long tick, string name, int tag = 0, float payload = 0f)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (tick < 0 || tick > DurationTicks || !float.IsFinite(payload))
        {
            throw new ArgumentOutOfRangeException(nameof(tick));
        }

        _events.Add(new(tick, name, tag, payload, _order++));
        return this;
    }

    /// <summary>Adds a camera shot. The highest priority, then latest-authored active shot is used.</summary>
    public SequenceDefinition AddCameraShot(
        long startTick,
        long durationTicks,
        CameraRig rig,
        int priority = 0,
        SequenceClipTiming timing = default(SequenceClipTiming))
    {
        ValidateRange(startTick, durationTicks);
        if (!Enum.IsDefined(rig.Kind))
        {
            throw new ArgumentException("Camera rig is uninitialized.", nameof(rig));
        }
        _ = rig.Evaluate(0f).Normalize();

        _cameraClips.Add(new(startTick, durationTicks, rig, priority,
            default(SequenceClipTiming).Equals(timing) ? new SequenceClipTiming(0f, 1f) : timing, _order++));
        return this;
    }

    /// <summary>Adds a nested sequence at an exact tick boundary.</summary>
    public SequenceDefinition AddNested(long startTick, SequenceDefinition sequence)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        if (startTick < 0 || startTick > DurationTicks)
        {
            throw new ArgumentOutOfRangeException(nameof(startTick));
        }

        _nested.Add(new(startTick, sequence, _order++));
        return this;
    }

    /// <summary>Validates and prepares an immutable, deterministic playback plan.</summary>
    /// <param name="maxClips">Maximum flattened clips and event boundaries.</param>
    public SequencePlan Prepare(int maxClips = 4096) => SequencePlan.Prepare(this, maxClips);

    internal IReadOnlyList<FloatClipDefinition> FloatClips => _floatClips;
    internal IReadOnlyList<TimelineClipDefinition> TimelineClips => _timelineClips;
    internal IReadOnlyList<EventDefinition> Events => _events;
    internal IReadOnlyList<CameraClipDefinition> CameraClips => _cameraClips;
    internal IReadOnlyList<NestedSequenceDefinition> Nested => _nested;

    private void ValidateRange(long startTick, long durationTicks)
    {
        if (startTick < 0 || durationTicks <= 0 || startTick > DurationTicks - durationTicks)
        {
            throw new ArgumentOutOfRangeException(nameof(startTick), "Clip range must be non-empty and inside the sequence duration.");
        }
    }
}

