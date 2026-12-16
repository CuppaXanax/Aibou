using System.Globalization;
using System.Numerics;
using Aibou.Animation.Curves;
using Aibou.Core.Time;

namespace Aibou.Cinematics.Animation;

/// <summary>Immutable flattened sequence data prepared off the evaluation path.</summary>
public sealed class SequencePlan
{
    private readonly FloatSequenceClip[] _floatClips;
    private readonly TimelineSequenceClip[] _timelineClips;
    private readonly SequenceEvaluationClip[] _evaluationClips;
    private readonly SequenceEvent[] _events;
    private readonly CameraSequenceClip[] _cameraClips;
    private SequencePlan(FrameRate rate, long durationTicks, FloatSequenceClip[] floatClips, TimelineSequenceClip[] timelineClips,
        SequenceEvaluationClip[] evaluationClips, SequenceEvent[] events,
        CameraSequenceClip[] cameraClips)
    {
        Rate = rate;
        DurationTicks = durationTicks;
        _floatClips = floatClips;
        _timelineClips = timelineClips;
        _evaluationClips = evaluationClips;
        _events = events;
        _cameraClips = cameraClips;
    }
    /// <summary>Gets the sequence tick rate.</summary>
    public FrameRate Rate { get; }

    /// <summary>Gets the sequence duration in ticks.</summary>
    public long DurationTicks { get; }

    /// <summary>Gets the flattened number of scalar clips.</summary>
    public int FloatClipCount => _floatClips.Length;

    /// <summary>Gets the flattened number of typed animation timeline clips.</summary>
    public int TimelineClipCount => _timelineClips.Length;

    /// <summary>Gets the flattened number of event boundaries.</summary>
    public int EventCount => _events.Length;

    /// <summary>Creates a player and validates every authored binding against explicit typed accessors.</summary>
    public SequencePlayer CreatePlayer(params SequenceFloatBinding[] bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        var typedBindings = new SequenceValueBinding[bindings.Length];
        for (int i = 0; i < bindings.Length; i++)
        {
            ArgumentNullException.ThrowIfNull(bindings[i]);
            typedBindings[i] = SequenceValueBinding.From(bindings[i]);
        }

        return CreateTypedPlayer(typedBindings);
    }

    /// <summary>Creates a player supporting scalar, vector and quaternion timeline bindings.</summary>
    public SequencePlayer CreateTypedPlayer(params SequenceValueBinding[] bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        var indexByName = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < bindings.Length; i++)
        {
            ArgumentNullException.ThrowIfNull(bindings[i]);
            if (!indexByName.TryAdd(bindings[i].Name, i))
            {
                throw new ArgumentException($"Duplicate sequence binding '{bindings[i].Name}'.", nameof(bindings));
            }
        }

        var clipBindingIndices = new int[_floatClips.Length];
        for (int i = 0; i < _floatClips.Length; i++)
        {
            if (!indexByName.TryGetValue(_floatClips[i].Binding, out clipBindingIndices[i]))
            {
                throw new ArgumentException($"Missing typed sequence binding '{_floatClips[i].Binding}'.", nameof(bindings));
            }
            if (bindings[clipBindingIndices[i]].ValueType != SequenceTrackValueType.Float)
            {
                throw new ArgumentException($"Sequence binding '{_floatClips[i].Binding}' must have float value type.", nameof(bindings));
            }
        }

        var timelineBindingIndices = new int[_timelineClips.Length][];
        for (int i = 0; i < _timelineClips.Length; i++)
        {
            SequenceTrackBinding[] tracks = _timelineClips[i].Tracks;
            int[] indices = timelineBindingIndices[i] = new int[tracks.Length];
            for (int j = 0; j < tracks.Length; j++)
            {
                SequenceTrackBinding track = tracks[j];
                if (!indexByName.TryGetValue(track.Binding, out indices[j]))
                {
                    throw new ArgumentException($"Missing typed sequence binding '{track.Binding}'.", nameof(bindings));
                }
                if (bindings[indices[j]].ValueType != track.ValueType)
                {
                    throw new ArgumentException($"Sequence binding '{track.Binding}' has the wrong value type.", nameof(bindings));
                }
            }
        }

        return new SequencePlayer(this, bindings, clipBindingIndices, timelineBindingIndices);
    }

    internal ReadOnlySpan<FloatSequenceClip> FloatClips => _floatClips;
    internal ReadOnlySpan<TimelineSequenceClip> TimelineClips => _timelineClips;
    internal ReadOnlySpan<SequenceEvaluationClip> EvaluationClips => _evaluationClips;
    internal ReadOnlySpan<SequenceEvent> Events => _events;
    internal ReadOnlySpan<CameraSequenceClip> CameraClips => _cameraClips;

    internal static SequencePlan Prepare(SequenceDefinition source, int maxClips)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxClips);
        var floats = new List<FloatSequenceClip>();
        var timelines = new List<TimelineSequenceClip>();
        var events = new List<SequenceEvent>();
        var cameras = new List<CameraSequenceClip>();
        var visiting = new HashSet<SequenceDefinition>(ReferenceEqualityComparer.Instance);
        Flatten(source, ExactTime.Zero, source.Rate, maxClips, string.Empty, visiting, floats, timelines, events, cameras);
        if (floats.Count + timelines.Count + cameras.Count > maxClips)
        {
            throw new InvalidOperationException($"Flattened sequence exceeds its {maxClips}-clip capacity.");
        }

        floats.Sort(static (a, b) => Compare(a.Priority, a.Order, b.Priority, b.Order));
        timelines.Sort(static (a, b) => Compare(a.Priority, a.Order, b.Priority, b.Order));
        cameras.Sort(static (a, b) => Compare(a.Priority, a.Order, b.Priority, b.Order));
        events.Sort(static (a, b) =>
        {
            int tick = a.Tick.CompareTo(b.Tick);
            return tick != 0 ? tick : string.CompareOrdinal(a.Order, b.Order);
        });

        var evaluationClips = new List<SequenceEvaluationClip>(floats.Count + timelines.Count);
        for (int i = 0; i < floats.Count; i++)
        {
            FloatSequenceClip clip = floats[i];
            evaluationClips.Add(new(0, i, clip.Priority, clip.Order));
        }
        for (int i = 0; i < timelines.Count; i++)
        {
            TimelineSequenceClip clip = timelines[i];
            evaluationClips.Add(new(1, i, clip.Priority, clip.Order));
        }
        evaluationClips.Sort(static (a, b) => Compare(a.Priority, a.Order, b.Priority, b.Order));

        return new(source.Rate, source.DurationTicks, floats.ToArray(), timelines.ToArray(),
            evaluationClips.ToArray(), events.ToArray(), cameras.ToArray());
    }

    private static void Flatten(SequenceDefinition definition, ExactTime offset, FrameRate rootRate, int maxClips,
        string orderPrefix, HashSet<SequenceDefinition> visiting, List<FloatSequenceClip> floats, List<TimelineSequenceClip> timelines, List<SequenceEvent> events,
        List<CameraSequenceClip> cameras)
    {
        if (!visiting.Add(definition))
        {
            throw new InvalidOperationException("Nested sequences must not contain cycles.");
        }

        if ((long)floats.Count + timelines.Count + cameras.Count + events.Count > maxClips)
        {
            throw new InvalidOperationException($"Flattened sequence exceeds its {maxClips}-item capacity.");
        }

        foreach (FloatClipDefinition clip in definition.FloatClips)
        {
            EnsureCapacity(floats.Count + timelines.Count + cameras.Count + events.Count, maxClips);
            long start = ToRootTick(offset.Add(ExactTime.FromTicks(clip.Start, definition.Rate)), rootRate);
            long end = ToRootTick(offset.Add(ExactTime.FromTicks(clip.Start + clip.Duration, definition.Rate)), rootRate);
            if (end <= start)
            {
                throw new InvalidOperationException("A clip collapses to zero duration when converted to the sequence rate.");
            }

            var curve = new FloatCurve(clip.Curve.Keys, clip.Curve.PreWrap, clip.Curve.PostWrap);
            ValidateCurve(curve);
            floats.Add(new(clip.Binding, start, end, curve, clip.Priority, clip.BlendMode, clip.Weight, clip.Timing, OrderKey(orderPrefix, clip.Order)));
        }

        foreach (TimelineClipDefinition clip in definition.TimelineClips)
        {
            EnsureCapacity(floats.Count + timelines.Count + cameras.Count + events.Count, maxClips);
            long start = ToRootTick(offset.Add(ExactTime.FromTicks(clip.Start, definition.Rate)), rootRate);
            long end = ToRootTick(offset.Add(ExactTime.FromTicks(clip.Start + clip.Duration, definition.Rate)), rootRate);
            if (end <= start)
            {
                throw new InvalidOperationException("A timeline clip collapses to zero duration when converted to the sequence rate.");
            }

            AnimationTimeline timeline = CopyTimeline(clip.Timeline, clip.Tracks);
            timelines.Add(new(start, end, timeline, clip.Tracks, clip.Timing, clip.Priority, OrderKey(orderPrefix, clip.Order)));
        }

        foreach (EventDefinition cue in definition.Events)
        {
            EnsureCapacity(floats.Count + timelines.Count + cameras.Count + events.Count, maxClips);
            long tick = ToRootTick(offset.Add(ExactTime.FromTicks(cue.Tick, definition.Rate)), rootRate);
            events.Add(new(tick, cue.Name, cue.Tag, cue.Payload, OrderKey(orderPrefix, cue.Order)));
        }

        foreach (CameraClipDefinition shot in definition.CameraClips)
        {
            EnsureCapacity(floats.Count + timelines.Count + cameras.Count + events.Count, maxClips);
            long start = ToRootTick(offset.Add(ExactTime.FromTicks(shot.Start, definition.Rate)), rootRate);
            long end = ToRootTick(offset.Add(ExactTime.FromTicks(shot.Start + shot.Duration, definition.Rate)), rootRate);
            if (end <= start)
            {
                throw new InvalidOperationException("A camera shot collapses to zero duration when converted to the sequence rate.");
            }

            cameras.Add(new(start, end, shot.Rig, shot.Priority, shot.Timing, OrderKey(orderPrefix, shot.Order)));
        }

        foreach (NestedSequenceDefinition nested in definition.Nested)
        {
            if (orderPrefix.Count(static c => c == '/') >= 128)
            {
                throw new InvalidOperationException("Nested sequence depth exceeds the 128-level preparation limit.");
            }

            ExactTime nestedEnd = ExactTime.FromTicks(nested.Start, definition.Rate)
                .Add(ExactTime.FromTicks(nested.Sequence.DurationTicks, nested.Sequence.Rate));
            if (nestedEnd.CompareTo(ExactTime.FromTicks(definition.DurationTicks, definition.Rate)) > 0)
            {
                throw new InvalidOperationException("Nested sequence extends beyond its parent duration.");
            }

            ExactTime childOffset = offset.Add(ExactTime.FromTicks(nested.Start, definition.Rate));
            Flatten(nested.Sequence, childOffset, rootRate, maxClips, OrderKey(orderPrefix, nested.Order) + "/", visiting, floats, timelines, events, cameras);
        }

        visiting.Remove(definition);
    }

    private static AnimationTimeline CopyTimeline(AnimationTimeline source, SequenceTrackBinding[] tracks)
    {
            float duration = source.Duration;
            if (!float.IsFinite(duration) || duration < 0f)
            {
                throw new InvalidOperationException("Timeline duration must be finite and non-negative.");
            }
            var result = new AnimationTimeline { WrapMode = CurveWrapMode.Clamp };
            for (int i = 0; i < tracks.Length; i++)
            {
                SequenceTrackBinding mapping = tracks[i];
                switch (mapping.ValueType)
                {
                    case SequenceTrackValueType.Float:
                    {
                        if (!source.TryGetFloatTrackIndex(mapping.TrackName, out int index))
                        {
                            throw new InvalidOperationException($"Missing float timeline track '{mapping.TrackName}'.");
                        }

                        FloatCurve original = source.GetFloatTrack(index);
                        var curve = new FloatCurve(original.Keys, original.PreWrap, original.PostWrap);
                        ValidateCurve(curve);
                        result.AddFloatTrack(mapping.TrackName, curve);
                        break;
                    }
                    case SequenceTrackValueType.Vector2:
                    {
                        if (!source.TryGetVector2TrackIndex(mapping.TrackName, out int index))
                        {
                            throw new InvalidOperationException($"Missing Vector2 timeline track '{mapping.TrackName}'.");
                        }

                        Vector2Curve original = source.GetVector2Track(index);
                        ValidateCurve(original.Keys, original.PreWrap, original.PostWrap);
                        result.AddVector2Track(mapping.TrackName, new Vector2Curve(original.Keys, original.PreWrap, original.PostWrap));
                        break;
                    }
                    case SequenceTrackValueType.Vector3:
                    {
                        if (!source.TryGetVector3TrackIndex(mapping.TrackName, out int index))
                        {
                            throw new InvalidOperationException($"Missing Vector3 timeline track '{mapping.TrackName}'.");
                        }

                        Vector3Curve original = source.GetVector3Track(index);
                        ValidateCurve(original.Keys, original.PreWrap, original.PostWrap);
                        result.AddVector3Track(mapping.TrackName, new Vector3Curve(original.Keys, original.PreWrap, original.PostWrap));
                        break;
                    }
                    case SequenceTrackValueType.Vector4:
                    {
                        if (!source.TryGetVector4TrackIndex(mapping.TrackName, out int index))
                        {
                            throw new InvalidOperationException($"Missing Vector4 timeline track '{mapping.TrackName}'.");
                        }

                        Vector4Curve original = source.GetVector4Track(index);
                        ValidateCurve(original.Keys, original.PreWrap, original.PostWrap);
                        result.AddVector4Track(mapping.TrackName, new Vector4Curve(original.Keys, original.PreWrap, original.PostWrap));
                        break;
                    }
                    case SequenceTrackValueType.Quaternion:
                    {
                        if (!source.TryGetQuaternionTrackIndex(mapping.TrackName, out int index))
                        {
                            throw new InvalidOperationException($"Missing quaternion timeline track '{mapping.TrackName}'.");
                        }

                        QuaternionCurve original = source.GetQuaternionTrack(index);
                        ValidateCurve(original.Keys, original.PreWrap, original.PostWrap);
                        result.AddQuaternionTrack(mapping.TrackName, new QuaternionCurve(original.Keys, original.PreWrap, original.PostWrap));
                        break;
                    }
                    default:
                        throw new InvalidOperationException("Unknown timeline value type.");
                }
            }

            result.Duration = source.Duration;
            return result;
        }

    private static void ValidateCurve<T>(ReadOnlySpan<Keyframe<T>> keys, CurveWrapMode preWrap, CurveWrapMode postWrap) where T : unmanaged
    {
        if (!Enum.IsDefined(preWrap) || !Enum.IsDefined(postWrap))
        {
            throw new InvalidOperationException("Timeline curve wrap modes must be valid.");
        }
            float previous = -1f;
            for (int i = 0; i < keys.Length; i++)
            {
                Keyframe<T> key = keys[i];
                T keyValue = key.Value;
                if (!float.IsFinite(key.Time) || key.Time < 0f || key.Time <= previous ||
                    !Enum.IsDefined(key.Interpolation) || !IsFinite(key.Value) || !IsFinite(key.InTangent) || !IsFinite(key.OutTangent) ||
                    (typeof(T) == typeof(Quaternion) &&
                     System.Runtime.CompilerServices.Unsafe.As<T, Quaternion>(ref keyValue).LengthSquared() <= 1e-12f))
                {
                    throw new InvalidOperationException("Timeline curves require finite values and strictly increasing non-negative key times.");
                }
                previous = key.Time;
            }
        }

    private static bool IsFinite<T>(T value) where T : unmanaged
    {
            if (typeof(T) == typeof(float))
        {
            return float.IsFinite(System.Runtime.CompilerServices.Unsafe.As<T, float>(ref value));
        }

        if (typeof(T) == typeof(Vector2))
            {
                Vector2 v = System.Runtime.CompilerServices.Unsafe.As<T, Vector2>(ref value);
                return float.IsFinite(v.X) && float.IsFinite(v.Y);
            }
            if (typeof(T) == typeof(Vector3))
            {
                Vector3 v = System.Runtime.CompilerServices.Unsafe.As<T, Vector3>(ref value);
                return float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
            }
            if (typeof(T) == typeof(Vector4))
            {
                Vector4 v = System.Runtime.CompilerServices.Unsafe.As<T, Vector4>(ref value);
                return float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z) && float.IsFinite(v.W);
            }
            if (typeof(T) == typeof(Quaternion))
            {
                Quaternion q = System.Runtime.CompilerServices.Unsafe.As<T, Quaternion>(ref value);
                return float.IsFinite(q.X) && float.IsFinite(q.Y) && float.IsFinite(q.Z) && float.IsFinite(q.W);
            }
            return false;
        }

    private static void ValidateCurve(FloatCurve curve)
    {
        if (!Enum.IsDefined(curve.PreWrap) || !Enum.IsDefined(curve.PostWrap))
        {
            throw new InvalidOperationException("Sequence curve wrap modes must be valid.");
        }
        ReadOnlySpan<Keyframe<float>> keys = curve.Keys;
        for (int i = 0; i < keys.Length; i++)
        {
            if (!float.IsFinite(keys[i].Time) || keys[i].Time < 0f || !float.IsFinite(keys[i].Value) ||
                !float.IsFinite(keys[i].InTangent) || !float.IsFinite(keys[i].OutTangent) ||
                !Enum.IsDefined(keys[i].Interpolation) || (i > 0 && keys[i].Time <= keys[i - 1].Time))
            {
                throw new InvalidOperationException("Sequence curves require finite values and strictly increasing non-negative key times.");
            }
        }
    }

    private static string OrderKey(string prefix, int order) => prefix + order.ToString("D10", CultureInfo.InvariantCulture);

    private static void EnsureCapacity(int currentCount, int maximum)
    {
        if (currentCount >= maximum)
        {
            throw new InvalidOperationException($"Flattened sequence exceeds its {maximum}-item capacity.");
        }
    }

    private static long ToRootTick(ExactTime time, FrameRate rootRate)
    {
        BigInteger numerator = time.Numerator * rootRate.Numerator;
        BigInteger denominator = time.Denominator * rootRate.Denominator;
        BigInteger tick = numerator / denominator;
        if (tick > long.MaxValue)
        {
            throw new OverflowException("A nested sequence boundary exceeds the signed root tick range.");
        }

        return (long)tick;
    }

    private static int Compare(int priorityA, string orderA, int priorityB, string orderB)
    {
        int priority = priorityA.CompareTo(priorityB);
        return priority != 0 ? priority : string.CompareOrdinal(orderA, orderB);
    }

    private readonly record struct ExactTime(BigInteger Numerator, BigInteger Denominator) : IComparable<ExactTime>
    {
        public static ExactTime Zero => new(BigInteger.Zero, BigInteger.One);

        public static ExactTime FromTicks(long ticks, FrameRate rate)
        {
            BigInteger numerator = (BigInteger)ticks * rate.Denominator;
            BigInteger denominator = rate.Numerator;
            BigInteger gcd = BigInteger.GreatestCommonDivisor(numerator, denominator);
            return new(numerator / gcd, denominator / gcd);
        }

        public ExactTime Add(ExactTime other)
        {
            BigInteger numerator = Numerator * other.Denominator + other.Numerator * Denominator;
            BigInteger denominator = Denominator * other.Denominator;
            BigInteger gcd = BigInteger.GreatestCommonDivisor(numerator, denominator);
            return new(numerator / gcd, denominator / gcd);
        }

        public int CompareTo(ExactTime other) => (Numerator * other.Denominator).CompareTo(other.Numerator * Denominator);
    }
}

