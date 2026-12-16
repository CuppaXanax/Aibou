using System.Globalization;
using System.Numerics;
using Aibou.Animation.Curves;
using Aibou.Core.Time;

namespace Aibou.Cinematics.Animation;

/// <summary>Immutable flattened sequence data prepared off the evaluation path.</summary>
public sealed class SequencePlan
{
    private readonly FloatSequenceClip[] _floatClips;
    private readonly SequenceEvent[] _events;
    private readonly CameraSequenceClip[] _cameraClips;
    private SequencePlan(FrameRate rate, long durationTicks, FloatSequenceClip[] floatClips, SequenceEvent[] events,
        CameraSequenceClip[] cameraClips)
    {
        Rate = rate;
        DurationTicks = durationTicks;
        _floatClips = floatClips;
        _events = events;
        _cameraClips = cameraClips;
    }
    /// <summary>Gets the sequence tick rate.</summary>
    public FrameRate Rate { get; }

    /// <summary>Gets the sequence duration in ticks.</summary>
    public long DurationTicks { get; }

    /// <summary>Gets the flattened number of scalar clips.</summary>
    public int FloatClipCount => _floatClips.Length;

    /// <summary>Gets the flattened number of event boundaries.</summary>
    public int EventCount => _events.Length;

    /// <summary>Creates a player and validates every authored binding against explicit typed accessors.</summary>
    public SequencePlayer CreatePlayer(params SequenceFloatBinding[] bindings)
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
        }

        return new SequencePlayer(this, bindings, clipBindingIndices);
    }

    internal ReadOnlySpan<FloatSequenceClip> FloatClips => _floatClips;
    internal ReadOnlySpan<SequenceEvent> Events => _events;
    internal ReadOnlySpan<CameraSequenceClip> CameraClips => _cameraClips;

    internal static SequencePlan Prepare(SequenceDefinition source, int maxClips)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxClips);
        var floats = new List<FloatSequenceClip>();
        var events = new List<SequenceEvent>();
        var cameras = new List<CameraSequenceClip>();
        var visiting = new HashSet<SequenceDefinition>(ReferenceEqualityComparer.Instance);
        Flatten(source, ExactTime.Zero, source.Rate, maxClips, string.Empty, visiting, floats, events, cameras);
        if (floats.Count + cameras.Count > maxClips)
        {
            throw new InvalidOperationException($"Flattened sequence exceeds its {maxClips}-clip capacity.");
        }

        floats.Sort(static (a, b) => Compare(a.Priority, a.Order, b.Priority, b.Order));
        cameras.Sort(static (a, b) => Compare(a.Priority, a.Order, b.Priority, b.Order));
        events.Sort(static (a, b) =>
        {
            int tick = a.Tick.CompareTo(b.Tick);
            return tick != 0 ? tick : string.CompareOrdinal(a.Order, b.Order);
        });

        return new(source.Rate, source.DurationTicks, floats.ToArray(), events.ToArray(), cameras.ToArray());
    }

    private static void Flatten(SequenceDefinition definition, ExactTime offset, FrameRate rootRate, int maxClips,
        string orderPrefix, HashSet<SequenceDefinition> visiting, List<FloatSequenceClip> floats, List<SequenceEvent> events,
        List<CameraSequenceClip> cameras)
    {
        if (!visiting.Add(definition))
        {
            throw new InvalidOperationException("Nested sequences must not contain cycles.");
        }

        if ((long)floats.Count + cameras.Count + events.Count > maxClips)
        {
            throw new InvalidOperationException($"Flattened sequence exceeds its {maxClips}-item capacity.");
        }

        foreach (FloatClipDefinition clip in definition.FloatClips)
        {
            EnsureCapacity(floats.Count + cameras.Count + events.Count, maxClips);
            long start = ToRootTick(offset.Add(ExactTime.FromTicks(clip.Start, definition.Rate)), rootRate);
            long end = ToRootTick(offset.Add(ExactTime.FromTicks(clip.Start + clip.Duration, definition.Rate)), rootRate);
            if (end <= start)
            {
                throw new InvalidOperationException("A clip collapses to zero duration when converted to the sequence rate.");
            }

            var curve = new FloatCurve(clip.Curve.Keys, clip.Curve.PreWrap, clip.Curve.PostWrap);
            ValidateCurve(curve);
            floats.Add(new(clip.Binding, start, end, curve, clip.Priority, clip.BlendMode, clip.Weight, OrderKey(orderPrefix, clip.Order)));
        }

        foreach (EventDefinition cue in definition.Events)
        {
            EnsureCapacity(floats.Count + cameras.Count + events.Count, maxClips);
            long tick = ToRootTick(offset.Add(ExactTime.FromTicks(cue.Tick, definition.Rate)), rootRate);
            events.Add(new(tick, cue.Name, cue.Tag, cue.Payload, OrderKey(orderPrefix, cue.Order)));
        }

        foreach (CameraClipDefinition shot in definition.CameraClips)
        {
            EnsureCapacity(floats.Count + cameras.Count + events.Count, maxClips);
            long start = ToRootTick(offset.Add(ExactTime.FromTicks(shot.Start, definition.Rate)), rootRate);
            long end = ToRootTick(offset.Add(ExactTime.FromTicks(shot.Start + shot.Duration, definition.Rate)), rootRate);
            if (end <= start)
            {
                throw new InvalidOperationException("A camera shot collapses to zero duration when converted to the sequence rate.");
            }

            cameras.Add(new(start, end, shot.Rig, shot.Priority, OrderKey(orderPrefix, shot.Order)));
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
            Flatten(nested.Sequence, childOffset, rootRate, maxClips, OrderKey(orderPrefix, nested.Order) + "/", visiting, floats, events, cameras);
        }

        visiting.Remove(definition);
    }

    private static void ValidateCurve(FloatCurve curve)
    {
        ReadOnlySpan<Keyframe<float>> keys = curve.Keys;
        for (int i = 0; i < keys.Length; i++)
        {
            if (!float.IsFinite(keys[i].Time) || keys[i].Time < 0f || !float.IsFinite(keys[i].Value) ||
                !float.IsFinite(keys[i].InTangent) || !float.IsFinite(keys[i].OutTangent) ||
                (i > 0 && keys[i].Time <= keys[i - 1].Time))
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

