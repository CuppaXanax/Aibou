using System.Numerics;
using Aibou.Animation.Curves;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;


/// <summary>Linearly interpolated transform track for a named element.</summary>
public sealed class VectorTransformTrack
{
    private readonly VectorTransformKeyframe[] _keys;
    private readonly AnimationTimeline? _timeline;
    private readonly int _positionTrackIndex;
    private readonly int _rotationTrackIndex;
    private readonly Vector2 _scale;
    private readonly float _opacity;

    /// <summary>Creates a validated, time-ordered transform track.</summary>
    public VectorTransformTrack(string targetName, ReadOnlySpan<VectorTransformKeyframe> keys)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetName);
        if (keys.IsEmpty)
        {
            throw new ArgumentException("At least one keyframe is required.", nameof(keys));
        }

        _keys = keys.ToArray();
        for (int i = 0; i < _keys.Length; i++)
        {
            if (!float.IsFinite(_keys[i].Time) || _keys[i].Time < 0 ||
                i > 0 && _keys[i].Time <= _keys[i - 1].Time ||
                !IsFinite(_keys[i].Value))
            {
                throw new ArgumentException("Keyframes need finite transforms and finite, non-negative, strictly increasing times.", nameof(keys));
            }
        }

        TargetName = targetName;
        _scale = Vector2.One;
        _opacity = 1;
    }

    /// <summary>The name of the animated path, text, or instance.</summary>
    public string TargetName { get; }

    /// <summary>Creates a transform binding that samples position and optional rotation from an existing animation timeline.</summary>
    public static VectorTransformTrack FromTimeline(string targetName, AnimationTimeline timeline, int positionTrackIndex,
        int rotationTrackIndex = -1, Vector2? scale = null, float opacity = 1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetName);
        ArgumentNullException.ThrowIfNull(timeline);
        _ = timeline.GetVector2Track(positionTrackIndex);
        if (rotationTrackIndex >= 0)
        {
            _ = timeline.GetFloatTrack(rotationTrackIndex);
        }

        Vector2 actualScale = scale ?? Vector2.One;
        if (!float.IsFinite(actualScale.X) || !float.IsFinite(actualScale.Y) || !float.IsFinite(opacity) || opacity is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(scale), "Scale must be finite and opacity must be in [0, 1].");
        }

        return new VectorTransformTrack(targetName, timeline, positionTrackIndex, rotationTrackIndex, actualScale, opacity);
    }

    /// <summary>Samples this track at time in seconds without allocating.</summary>
    public VectorTransform2D Sample(float time)
    {
        if (!float.IsFinite(time))
        {
            throw new ArgumentOutOfRangeException(nameof(time));
        }

        if (_timeline is not null)
        {
            Vector2 position = _timeline.SampleVector2(_positionTrackIndex, time);
            float rotation = _rotationTrackIndex >= 0 ? _timeline.SampleFloat(_rotationTrackIndex, time) : 0;
            return new(position, rotation, _scale, _opacity);
        }

        if (time <= _keys[0].Time || _keys.Length == 1)
        {
            return _keys[0].Value;
        }

        int last = _keys.Length - 1;
        if (time >= _keys[last].Time)
        {
            return _keys[last].Value;
        }

        int low = 0, high = last;
        while (low + 1 < high)
        {
            int middle = low + ((high - low) >> 1);
            if (_keys[middle].Time <= time)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        VectorTransformKeyframe a = _keys[low], b = _keys[high];
        float amount = (time - a.Time) / (b.Time - a.Time);
        return new(
            Vector2.Lerp(a.Value.Position, b.Value.Position, amount),
            LerpAngle(a.Value.Rotation, b.Value.Rotation, amount),
            Vector2.Lerp(a.Value.Scale, b.Value.Scale, amount),
            float.Lerp(a.Value.Opacity, b.Value.Opacity, amount));
    }

    private static float LerpAngle(float a, float b, float t)
    {
        float delta = MathF.IEEERemainder(b - a, MathF.Tau);
        return a + delta * t;
    }

    internal static bool IsFinite(VectorTransform2D value) =>
        float.IsFinite(value.Position.X) && float.IsFinite(value.Position.Y) &&
        float.IsFinite(value.Rotation) && float.IsFinite(value.Scale.X) &&
        float.IsFinite(value.Scale.Y) && float.IsFinite(value.Opacity) &&
        value.Opacity is >= 0 and <= 1;

    private VectorTransformTrack(string targetName, AnimationTimeline timeline, int positionTrackIndex,
        int rotationTrackIndex, Vector2 scale, float opacity)
    {
        TargetName = targetName;
        _timeline = timeline;
        _positionTrackIndex = positionTrackIndex;
        _rotationTrackIndex = rotationTrackIndex;
        _scale = scale;
        _opacity = opacity;
        _keys = [];
    }
}

