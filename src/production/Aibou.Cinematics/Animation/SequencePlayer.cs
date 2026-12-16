using Aibou.Animation.Curves;

namespace Aibou.Cinematics.Animation;

/// <summary>Deterministic random-access sequence evaluator over captured property baselines.</summary>
public sealed class SequencePlayer
{
    private readonly SequencePlan _plan;
    private readonly SequenceValueBinding[] _bindings;
    private readonly int[] _clipBindingIndices;
    private readonly SequenceValue[] _baselines;
    private readonly SequenceValue[] _values;
    private readonly TimelinePlayer[] _timelinePlayers;
    private readonly TimelineTrackPlayer[][] _timelineTrackPlayers;
    private bool _hasTime;

    internal SequencePlayer(
        SequencePlan plan,
        SequenceValueBinding[] bindings,
        int[] clipBindingIndices,
        int[][] timelineBindingIndices)
    {
        _plan = plan;
        _bindings = (SequenceValueBinding[])bindings.Clone();
        _clipBindingIndices = clipBindingIndices;
        _baselines = new SequenceValue[bindings.Length];
        _values = new SequenceValue[bindings.Length];
        for (int i = 0; i < bindings.Length; i++)
        {
            _baselines[i] = bindings[i].Capture();
            if (!_baselines[i].IsFinite())
            {
                throw new ArgumentException($"Binding '{bindings[i].Name}' captured an invalid baseline.", nameof(bindings));
            }
        }

        ReadOnlySpan<TimelineSequenceClip> clips = plan.TimelineClips;
        _timelinePlayers = new TimelinePlayer[clips.Length];
        _timelineTrackPlayers = new TimelineTrackPlayer[clips.Length][];
        for (int i = 0; i < clips.Length; i++)
        {
            TimelineSequenceClip clip = clips[i];
            _timelinePlayers[i] = new TimelinePlayer(clip.Timeline);
            SequenceTrackBinding[] mappings = clip.Tracks;
            var trackPlayers = _timelineTrackPlayers[i] = new TimelineTrackPlayer[mappings.Length];
            for (int j = 0; j < mappings.Length; j++)
            {
                SequenceTrackBinding mapping = mappings[j];
                int trackIndex = mapping.ValueType switch
                {
                    SequenceTrackValueType.Float when _timelinePlayers[i].TryGetFloatTrackIndex(mapping.TrackName, out int index) => index,
                    SequenceTrackValueType.Vector2 when _timelinePlayers[i].TryGetVector2TrackIndex(mapping.TrackName, out int index) => index,
                    SequenceTrackValueType.Vector3 when _timelinePlayers[i].TryGetVector3TrackIndex(mapping.TrackName, out int index) => index,
                    SequenceTrackValueType.Vector4 when _timelinePlayers[i].TryGetVector4TrackIndex(mapping.TrackName, out int index) => index,
                    SequenceTrackValueType.Quaternion when _timelinePlayers[i].TryGetQuaternionTrackIndex(mapping.TrackName, out int index) => index,
                    _ => throw new InvalidOperationException($"Prepared timeline is missing track '{mapping.TrackName}'.")
                };
                trackPlayers[j] = new(timelineBindingIndices[i][j], trackIndex, mapping.ValueType, mapping.BlendMode, mapping.Weight);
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
                pose = clip.Rig.Evaluate(clip.Timing.Map(progress, 1f));
            }
        }

        return pose;
    }

    private void Sample(long tick)
    {
        Array.Copy(_baselines, _values, _baselines.Length);
        ReadOnlySpan<SequenceEvaluationClip> clips = _plan.EvaluationClips;
        for (int i = 0; i < clips.Length; i++)
        {
            SequenceEvaluationClip clip = clips[i];
            if (clip.Kind == 0)
            {
                SampleFloatClip(clip.Index, tick);
            }
            else
            {
                SampleTimelineClip(clip.Index, tick);
            }
        }

        for (int i = 0; i < _bindings.Length; i++)
        {
            _bindings[i].Apply(_values[i]);
        }
    }

    private void SampleFloatClip(int index, long tick)
    {
        FloatSequenceClip clip = _plan.FloatClips[index];
        if (tick < clip.Start || tick >= clip.End || clip.Weight == 0f)
        {
            return;
        }

        int bindingIndex = _clipBindingIndices[index];
        float progress = (float)((double)(tick - clip.Start) / (clip.End - clip.Start));
        float sourceTime = clip.Timing.Map(progress, clip.Curve.Duration);
        float value = clip.Curve.Evaluate(sourceTime);
        _values[bindingIndex] = SequenceValue.Blend(_values[bindingIndex], _baselines[bindingIndex],
            SequenceValue.From(value), clip.Weight, clip.BlendMode);
    }

    private void SampleTimelineClip(int index, long tick)
    {
        TimelineSequenceClip clip = _plan.TimelineClips[index];
        if (tick < clip.Start || tick >= clip.End)
        {
            return;
        }

        float progress = (float)((double)(tick - clip.Start) / (clip.End - clip.Start));
        _timelinePlayers[index].Seek(clip.Timing.Map(progress, clip.Timeline.Duration));
        TimelineTrackPlayer[] tracks = _timelineTrackPlayers[index];
        for (int i = 0; i < tracks.Length; i++)
        {
            TimelineTrackPlayer track = tracks[i];
            if (track.Weight == 0f)
            {
                continue;
            }
            SequenceValue value = track.ValueType switch
            {
                SequenceTrackValueType.Float => SequenceValue.From(_timelinePlayers[index].SampleFloat(track.TrackIndex)),
                SequenceTrackValueType.Vector2 => SequenceValue.From(_timelinePlayers[index].SampleVector2(track.TrackIndex)),
                SequenceTrackValueType.Vector3 => SequenceValue.From(_timelinePlayers[index].SampleVector3(track.TrackIndex)),
                SequenceTrackValueType.Vector4 => SequenceValue.From(_timelinePlayers[index].SampleVector4(track.TrackIndex)),
                SequenceTrackValueType.Quaternion => SequenceValue.From(_timelinePlayers[index].SampleQuaternion(track.TrackIndex)),
                _ => throw new InvalidOperationException("Unknown timeline value type.")
            };
            int bindingIndex = track.BindingIndex;
            _values[bindingIndex] = SequenceValue.Blend(_values[bindingIndex], _baselines[bindingIndex], value, track.Weight, track.BlendMode);
        }
    }

    private readonly record struct TimelineTrackPlayer(
        int BindingIndex,
        int TrackIndex,
        SequenceTrackValueType ValueType,
        SequenceBlendMode BlendMode,
        float Weight);
}
