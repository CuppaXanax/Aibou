using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aibou.Animation.Curves;
using Aibou.Core.Time;

namespace Aibou.Cinematics.Animation;

/// <summary>Versioned, deterministic JSON persistence for authored sequences.</summary>
public static class SequenceJsonSerializer
{
    private const int CurrentVersion = 1;
    private const int MaximumDocumentBytes = 16 * 1024 * 1024;

    /// <summary>Serializes a sequence as stable, indented UTF-8 JSON.</summary>
    public static byte[] Serialize(SequenceDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        _ = definition.Prepare();
        Document document = WriteSequence(definition, new HashSet<SequenceDefinition>(ReferenceEqualityComparer.Instance), 0);
        return JsonSerializer.SerializeToUtf8Bytes(document, SequenceJsonContext.Default.Document);
    }

    /// <summary>Deserializes and validates a sequence document without reflection-based type discovery.</summary>
    public static SequenceDefinition Deserialize(ReadOnlySpan<byte> utf8Json)
    {
        if (utf8Json.IsEmpty || utf8Json.Length > MaximumDocumentBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(utf8Json), $"Sequence documents must contain between 1 and {MaximumDocumentBytes} bytes.");
        }

        try
        {
            Document document = JsonSerializer.Deserialize(utf8Json, SequenceJsonContext.Default.Document)
                ?? throw new JsonException("Sequence document is empty.");
            if (document.Version != CurrentVersion)
            {
                throw new JsonException($"Unsupported sequence document version {document.Version}.");
            }

            SequenceDefinition definition = ReadSequence(document, 0);
            _ = definition.Prepare();
            return definition;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or
            OverflowException or NullReferenceException or IndexOutOfRangeException)
        {
            throw new JsonException("Sequence document failed validation.", exception);
        }
    }

    private static Document WriteSequence(SequenceDefinition source, HashSet<SequenceDefinition> visiting, int depth)
    {
        if (depth > 128 || !visiting.Add(source))
        {
            throw new InvalidOperationException("Sequences cannot contain cycles or exceed 128 levels of nesting.");
        }

        var result = new Document
        {
            Version = CurrentVersion,
            RateNumerator = source.Rate.Numerator,
            RateDenominator = source.Rate.Denominator,
            DurationTicks = source.DurationTicks
        };
        foreach (FloatClipDefinition clip in source.FloatClips)
        {
            var track = new TrackDocument
            {
                Binding = clip.Binding,
                TrackName = clip.Binding,
                ValueType = (int)SequenceTrackValueType.Float,
                BlendMode = (int)clip.BlendMode,
                Weight = clip.Weight,
                PreWrap = (int)clip.Curve.PreWrap,
                PostWrap = (int)clip.Curve.PostWrap,
                Keys = new KeyDocument[clip.Curve.KeyCount]
            };
            ReadOnlySpan<Keyframe<float>> keys = clip.Curve.Keys;
            for (int i = 0; i < keys.Length; i++)
            {
                track.Keys[i] = WriteKey(keys[i].Time, [keys[i].Value], [keys[i].InTangent], [keys[i].OutTangent], keys[i].Interpolation);
            }
            result.FloatClips.Add(new FloatClipDocument
            {
                Start = clip.Start,
                Duration = clip.Duration,
                Priority = clip.Priority,
                Timing = WriteTiming(clip.Timing),
                Track = track,
                Order = clip.Order
            });
        }

        foreach (TimelineClipDefinition clip in source.TimelineClips)
        {
            var tracks = new TrackDocument[clip.Tracks.Length];
            for (int i = 0; i < clip.Tracks.Length; i++)
            {
                SequenceTrackBinding mapping = clip.Tracks[i];
                tracks[i] = WriteTrack(clip.Timeline, mapping);
            }
            result.TimelineClips.Add(new TimelineClipDocument
            {
                Start = clip.Start,
                Duration = clip.Duration,
                TimelineDuration = clip.Timeline.Duration,
                Priority = clip.Priority,
                Timing = WriteTiming(clip.Timing),
                Tracks = tracks,
                Order = clip.Order
            });
        }

        foreach (EventDefinition cue in source.Events)
        {
            result.Events.Add(new EventDocument { Tick = cue.Tick, Name = cue.Name, Tag = cue.Tag, Payload = cue.Payload, Order = cue.Order });
        }

        foreach (CameraClipDefinition shot in source.CameraClips)
        {
            CameraRig rig = shot.Rig;
            result.CameraClips.Add(new CameraClipDocument
            {
                Start = shot.Start,
                Duration = shot.Duration,
                Priority = shot.Priority,
                Timing = WriteTiming(shot.Timing),
                Order = shot.Order,
                Rig = new RigDocument
                {
                    Kind = (int)rig.Kind,
                    From = [rig.SerializedFrom.X, rig.SerializedFrom.Y, rig.SerializedFrom.Z],
                    To = [rig.SerializedTo.X, rig.SerializedTo.Y, rig.SerializedTo.Z],
                    Rotation = [rig.SerializedRotation.X, rig.SerializedRotation.Y, rig.SerializedRotation.Z, rig.SerializedRotation.W],
                    A = rig.SerializedA,
                    B = rig.SerializedB,
                    C = rig.SerializedC,
                    SensorWidth = rig.SerializedLens.SensorWidthMillimeters,
                    SensorHeight = rig.SerializedLens.SensorHeightMillimeters,
                    FocalLength = rig.SerializedLens.FocalLengthMillimeters,
                    Aperture = rig.SerializedLens.ApertureFNumber,
                    FocusDistance = rig.SerializedLens.FocusDistanceMeters,
                    LensShift = [rig.SerializedLens.LensShift.X, rig.SerializedLens.LensShift.Y]
                }
            });
        }

        foreach (NestedSequenceDefinition nested in source.Nested)
        {
            result.Nested.Add(new NestedDocument
            {
                Start = nested.Start,
                Order = nested.Order,
                Sequence = WriteSequence(nested.Sequence, visiting, depth + 1)
            });
        }
        visiting.Remove(source);
        return result;
    }

    private static TrackDocument WriteTrack(AnimationTimeline timeline, SequenceTrackBinding mapping)
    {
        var result = new TrackDocument
        {
            Binding = mapping.Binding,
            TrackName = mapping.TrackName,
            ValueType = (int)mapping.ValueType,
            BlendMode = (int)mapping.BlendMode,
            Weight = mapping.Weight
        };
        switch (mapping.ValueType)
        {
            case SequenceTrackValueType.Float:
                if (!timeline.TryGetFloatTrackIndex(mapping.TrackName, out int fi))
                {
                    throw new InvalidOperationException($"Missing float timeline track '{mapping.TrackName}'.");
                }

                FloatCurve f = timeline.GetFloatTrack(fi);
                result.PreWrap = (int)f.PreWrap;
                result.PostWrap = (int)f.PostWrap;
                result.Keys = new KeyDocument[f.KeyCount];
                ReadOnlySpan<Keyframe<float>> fkeys = f.Keys;
                for (int i = 0; i < fkeys.Length; i++)
                {
                    result.Keys[i] = WriteKey(fkeys[i].Time, [fkeys[i].Value], [fkeys[i].InTangent], [fkeys[i].OutTangent], fkeys[i].Interpolation);
                }

                break;
            case SequenceTrackValueType.Vector2:
                if (!timeline.TryGetVector2TrackIndex(mapping.TrackName, out int v2i))
                {
                    throw new InvalidOperationException($"Missing Vector2 timeline track '{mapping.TrackName}'.");
                }

                Vector2Curve v2 = timeline.GetVector2Track(v2i);
                result.PreWrap = (int)v2.PreWrap;
                result.PostWrap = (int)v2.PostWrap;
                result.Keys = new KeyDocument[v2.KeyCount];
                ReadOnlySpan<Keyframe<Vector2>> v2keys = v2.Keys;
                for (int i = 0; i < v2keys.Length; i++)
                {
                    result.Keys[i] = WriteKey(v2keys[i].Time, [v2keys[i].Value.X, v2keys[i].Value.Y], [v2keys[i].InTangent.X, v2keys[i].InTangent.Y], [v2keys[i].OutTangent.X, v2keys[i].OutTangent.Y], v2keys[i].Interpolation);
                }

                break;
            case SequenceTrackValueType.Vector3:
                if (!timeline.TryGetVector3TrackIndex(mapping.TrackName, out int v3i))
                {
                    throw new InvalidOperationException($"Missing Vector3 timeline track '{mapping.TrackName}'.");
                }

                Vector3Curve v3 = timeline.GetVector3Track(v3i);
                result.PreWrap = (int)v3.PreWrap;
                result.PostWrap = (int)v3.PostWrap;
                result.Keys = new KeyDocument[v3.KeyCount];
                ReadOnlySpan<Keyframe<Vector3>> v3keys = v3.Keys;
                for (int i = 0; i < v3keys.Length; i++)
                {
                    result.Keys[i] = WriteKey(v3keys[i].Time, [v3keys[i].Value.X, v3keys[i].Value.Y, v3keys[i].Value.Z], [v3keys[i].InTangent.X, v3keys[i].InTangent.Y, v3keys[i].InTangent.Z], [v3keys[i].OutTangent.X, v3keys[i].OutTangent.Y, v3keys[i].OutTangent.Z], v3keys[i].Interpolation);
                }

                break;
            case SequenceTrackValueType.Vector4:
                if (!timeline.TryGetVector4TrackIndex(mapping.TrackName, out int v4i))
                {
                    throw new InvalidOperationException($"Missing Vector4 timeline track '{mapping.TrackName}'.");
                }

                Vector4Curve v4 = timeline.GetVector4Track(v4i);
                result.PreWrap = (int)v4.PreWrap;
                result.PostWrap = (int)v4.PostWrap;
                result.Keys = new KeyDocument[v4.KeyCount];
                ReadOnlySpan<Keyframe<Vector4>> v4keys = v4.Keys;
                for (int i = 0; i < v4keys.Length; i++)
                {
                    result.Keys[i] = WriteKey(v4keys[i].Time, [v4keys[i].Value.X, v4keys[i].Value.Y, v4keys[i].Value.Z, v4keys[i].Value.W], [v4keys[i].InTangent.X, v4keys[i].InTangent.Y, v4keys[i].InTangent.Z, v4keys[i].InTangent.W], [v4keys[i].OutTangent.X, v4keys[i].OutTangent.Y, v4keys[i].OutTangent.Z, v4keys[i].OutTangent.W], v4keys[i].Interpolation);
                }

                break;
            case SequenceTrackValueType.Quaternion:
                if (!timeline.TryGetQuaternionTrackIndex(mapping.TrackName, out int qi))
                {
                    throw new InvalidOperationException($"Missing quaternion timeline track '{mapping.TrackName}'.");
                }

                QuaternionCurve q = timeline.GetQuaternionTrack(qi);
                result.PreWrap = (int)q.PreWrap;
                result.PostWrap = (int)q.PostWrap;
                result.Keys = new KeyDocument[q.KeyCount];
                ReadOnlySpan<Keyframe<Quaternion>> qkeys = q.Keys;
                for (int i = 0; i < qkeys.Length; i++)
                {
                    result.Keys[i] = WriteKey(qkeys[i].Time, [qkeys[i].Value.X, qkeys[i].Value.Y, qkeys[i].Value.Z, qkeys[i].Value.W], [qkeys[i].InTangent.X, qkeys[i].InTangent.Y, qkeys[i].InTangent.Z, qkeys[i].InTangent.W], [qkeys[i].OutTangent.X, qkeys[i].OutTangent.Y, qkeys[i].OutTangent.Z, qkeys[i].OutTangent.W], qkeys[i].Interpolation);
                }

                break;
        }
        return result;
    }

    private static SequenceDefinition ReadSequence(Document document, int depth)
    {
        if (depth > 128)
        {
            throw new JsonException("Sequence nesting exceeds 128 levels.");
        }

        var definition = new SequenceDefinition(new FrameRate(document.RateNumerator, document.RateDenominator), document.DurationTicks);
        var ordered = new List<(int Order, int Kind, int Index)>();
        for (int i = 0; i < document.FloatClips.Count; i++)
        {
            ordered.Add((document.FloatClips[i].Order, 0, i));
        }

        for (int i = 0; i < document.TimelineClips.Count; i++)
        {
            ordered.Add((document.TimelineClips[i].Order, 1, i));
        }

        for (int i = 0; i < document.Events.Count; i++)
        {
            ordered.Add((document.Events[i].Order, 2, i));
        }

        for (int i = 0; i < document.CameraClips.Count; i++)
        {
            ordered.Add((document.CameraClips[i].Order, 3, i));
        }

        for (int i = 0; i < document.Nested.Count; i++)
        {
            ordered.Add((document.Nested[i].Order, 4, i));
        }

        ordered.Sort(static (a, b) => a.Order.CompareTo(b.Order));
        for (int i = 0; i < ordered.Count; i++)
        {
            if (ordered[i].Order < 0 || (i > 0 && ordered[i].Order == ordered[i - 1].Order))
            {
                throw new JsonException("Sequence authoring order values must be unique and non-negative.");
            }
        }

        foreach ((_, int kind, int index) in ordered)
        {
            switch (kind)
            {
                case 0:
                    {
                        FloatClipDocument clip = document.FloatClips[index];
                        FloatCurve curve = ReadFloatCurve(clip.Track);
                        definition.AddFloatClip(clip.Track.Binding, clip.Start, clip.Duration, curve, clip.Priority,
                            (SequenceBlendMode)clip.Track.BlendMode, clip.Track.Weight, ReadTiming(clip.Timing));
                        break;
                    }
                case 1:
                    {
                        TimelineClipDocument clip = document.TimelineClips[index];
                        if (!float.IsFinite(clip.TimelineDuration) || clip.TimelineDuration < 0f)
                        {
                            throw new JsonException("Timeline duration must be finite and non-negative.");
                        }
                        var timeline = new AnimationTimeline();
                        var mappings = new SequenceTrackBinding[clip.Tracks.Length];
                        for (int i = 0; i < clip.Tracks.Length; i++)
                        {
                            TrackDocument track = clip.Tracks[i];
                            mappings[i] = new(track.Binding, track.TrackName, (SequenceTrackValueType)track.ValueType,
                                (SequenceBlendMode)track.BlendMode, track.Weight);
                            AddTrack(timeline, track);
                        }
                        timeline.Duration = clip.TimelineDuration;
                        definition.AddTimelineClip(clip.Start, clip.Duration, timeline, mappings, clip.Priority, ReadTiming(clip.Timing));
                        break;
                    }
                case 2:
                    {
                        EventDocument cue = document.Events[index];
                        definition.AddEvent(cue.Tick, cue.Name, cue.Tag, cue.Payload);
                        break;
                    }
                case 3:
                    {
                        CameraClipDocument clip = document.CameraClips[index];
                        definition.AddCameraShot(clip.Start, clip.Duration, ReadRig(clip.Rig), clip.Priority, ReadTiming(clip.Timing));
                        break;
                    }
                case 4:
                    {
                        NestedDocument nested = document.Nested[index];
                        definition.AddNested(nested.Start, ReadSequence(nested.Sequence, depth + 1));
                        break;
                    }
            }
        }
        return definition;
    }

    private static void AddTrack(AnimationTimeline timeline, TrackDocument track)
    {
        CurveWrapMode pre = (CurveWrapMode)track.PreWrap;
        CurveWrapMode post = (CurveWrapMode)track.PostWrap;
        switch ((SequenceTrackValueType)track.ValueType)
        {
            case SequenceTrackValueType.Float:
                timeline.AddFloatTrack(track.TrackName, ReadFloatCurve(track));
                break;
            case SequenceTrackValueType.Vector2:
                {
                    var curve = new Vector2Curve { PreWrap = pre, PostWrap = post };
                    foreach (KeyDocument key in track.Keys)
                    {
                        curve.AddKey(new(key.Time, ToVector2(key.Value), ToVector2(key.InTangent), ToVector2(key.OutTangent), (CurveInterpolationMode)key.Interpolation));
                    }

                    timeline.AddVector2Track(track.TrackName, curve);
                    break;
                }
            case SequenceTrackValueType.Vector3:
                {
                    var curve = new Vector3Curve { PreWrap = pre, PostWrap = post };
                    foreach (KeyDocument key in track.Keys)
                    {
                        curve.AddKey(new(key.Time, ToVector3(key.Value), ToVector3(key.InTangent), ToVector3(key.OutTangent), (CurveInterpolationMode)key.Interpolation));
                    }

                    timeline.AddVector3Track(track.TrackName, curve);
                    break;
                }
            case SequenceTrackValueType.Vector4:
                {
                    var curve = new Vector4Curve { PreWrap = pre, PostWrap = post };
                    foreach (KeyDocument key in track.Keys)
                    {
                        curve.AddKey(new(key.Time, ToVector4(key.Value), ToVector4(key.InTangent), ToVector4(key.OutTangent), (CurveInterpolationMode)key.Interpolation));
                    }

                    timeline.AddVector4Track(track.TrackName, curve);
                    break;
                }
            case SequenceTrackValueType.Quaternion:
                {
                    var curve = new QuaternionCurve { PreWrap = pre, PostWrap = post };
                    foreach (KeyDocument key in track.Keys)
                    {
                        curve.AddKey(new(key.Time, ToQuaternion(key.Value), ToQuaternion(key.InTangent), ToQuaternion(key.OutTangent), (CurveInterpolationMode)key.Interpolation));
                    }

                    timeline.AddQuaternionTrack(track.TrackName, curve);
                    break;
                }
            default:
                throw new JsonException("Unknown timeline track value type.");
        }
    }

    private static FloatCurve ReadFloatCurve(TrackDocument track)
    {
        var curve = new FloatCurve { PreWrap = (CurveWrapMode)track.PreWrap, PostWrap = (CurveWrapMode)track.PostWrap };
        foreach (KeyDocument key in track.Keys)
        {
            if (key.Value.Length != 1 || key.InTangent.Length != 1 || key.OutTangent.Length != 1)
            {
                throw new JsonException("Scalar keyframes require one component.");
            }

            curve.AddKey(new(key.Time, key.Value[0], key.InTangent[0], key.OutTangent[0], (CurveInterpolationMode)key.Interpolation));
        }
        return curve;
    }

    private static CameraRig ReadRig(RigDocument rig)
    {
        var lens = new CameraLens(rig.SensorWidth, rig.SensorHeight, rig.FocalLength, rig.Aperture, rig.FocusDistance,
            new Vector2(RequireCount(rig.LensShift, 2)[0], rig.LensShift[1]));
        Vector3 from = ToVector3(rig.From);
        Vector3 to = ToVector3(rig.To);
        Quaternion rotation = ToQuaternion(rig.Rotation);
        return CameraRig.FromSerialized((CameraRigKind)rig.Kind, from, to, rotation, rig.A, rig.B, rig.C, lens);
    }

    private static KeyDocument WriteKey(float time, float[] value, float[] incoming, float[] outgoing, CurveInterpolationMode mode) =>
        new() { Time = time, Value = value, InTangent = incoming, OutTangent = outgoing, Interpolation = (int)mode };

    private static TimingDocument WriteTiming(SequenceClipTiming timing) =>
        new() { SourceStart = timing.SourceStart, SourceEnd = timing.SourceEnd, Easing = (int)timing.Easing };

    private static SequenceClipTiming ReadTiming(TimingDocument timing) =>
        new(timing.SourceStart, timing.SourceEnd, (SequenceEasing)timing.Easing);

    private static Vector2 ToVector2(float[] values)
    {
        RequireCount(values, 2);
        return new(values[0], values[1]);
    }

    private static Vector3 ToVector3(float[] values)
    {
        RequireCount(values, 3);
        return new(values[0], values[1], values[2]);
    }

    private static Vector4 ToVector4(float[] values)
    {
        RequireCount(values, 4);
        return new(values[0], values[1], values[2], values[3]);
    }

    private static Quaternion ToQuaternion(float[] values)
    {
        RequireCount(values, 4);
        return new(values[0], values[1], values[2], values[3]);
    }

    private static float[] RequireCount(float[] values, int count) =>
        values is not null && values.Length == count ? values : throw new JsonException($"Expected {count} numeric components.");

    internal sealed class Document
    {
        public int Version { get; set; }
        public int RateNumerator { get; set; }
        public int RateDenominator { get; set; }
        public long DurationTicks { get; set; }
        public List<FloatClipDocument> FloatClips { get; set; } = [];
        public List<TimelineClipDocument> TimelineClips { get; set; } = [];
        public List<EventDocument> Events { get; set; } = [];
        public List<CameraClipDocument> CameraClips { get; set; } = [];
        public List<NestedDocument> Nested { get; set; } = [];
    }

    internal sealed class FloatClipDocument
    {
        public long Start { get; set; }
        public long Duration { get; set; }
        public int Priority { get; set; }
        public int Order { get; set; }
        public TimingDocument Timing { get; set; } = new();
        public TrackDocument Track { get; set; } = new();
    }

    internal sealed class TimelineClipDocument
    {
        public long Start { get; set; }
        public long Duration { get; set; }
        public float TimelineDuration { get; set; }
        public int Priority { get; set; }
        public int Order { get; set; }
        public TimingDocument Timing { get; set; } = new();
        public TrackDocument[] Tracks { get; set; } = [];
    }

    internal sealed class TrackDocument
    {
        public string Binding { get; set; } = string.Empty;
        public string TrackName { get; set; } = string.Empty;
        public int ValueType { get; set; }
        public int BlendMode { get; set; }
        public float Weight { get; set; } = 1f;
        public int PreWrap { get; set; }
        public int PostWrap { get; set; }
        public KeyDocument[] Keys { get; set; } = [];
    }

    internal sealed class KeyDocument
    {
        public float Time { get; set; }
        public float[] Value { get; set; } = [];
        public float[] InTangent { get; set; } = [];
        public float[] OutTangent { get; set; } = [];
        public int Interpolation { get; set; }
    }

    internal sealed class TimingDocument
    {
        public float SourceStart { get; set; }
        public float SourceEnd { get; set; } = 1f;
        public int Easing { get; set; }
    }

    internal sealed class EventDocument
    {
        public long Tick { get; set; }
        public string Name { get; set; } = string.Empty;
        public int Tag { get; set; }
        public float Payload { get; set; }
        public int Order { get; set; }
    }

    internal sealed class CameraClipDocument
    {
        public long Start { get; set; }
        public long Duration { get; set; }
        public int Priority { get; set; }
        public int Order { get; set; }
        public TimingDocument Timing { get; set; } = new();
        public RigDocument Rig { get; set; } = new();
    }

    internal sealed class RigDocument
    {
        public int Kind { get; set; }
        public float[] From { get; set; } = [];
        public float[] To { get; set; } = [];
        public float[] Rotation { get; set; } = [];
        public float A { get; set; }
        public float B { get; set; }
        public float C { get; set; }
        public float SensorWidth { get; set; }
        public float SensorHeight { get; set; }
        public float FocalLength { get; set; }
        public float Aperture { get; set; }
        public float FocusDistance { get; set; }
        public float[] LensShift { get; set; } = [];
    }

    internal sealed class NestedDocument
    {
        public long Start { get; set; }
        public int Order { get; set; }
        public Document Sequence { get; set; } = new();
    }
}
