using Aibou.Core.Math;

namespace Aibou.Animation.Curves;

/// <summary>
/// A sorted scalar keyframe curve supporting <see cref="CurveInterpolationMode.Step"/>,
/// <see cref="CurveInterpolationMode.Linear"/>, and <see cref="CurveInterpolationMode.CubicHermite"/> evaluation
/// with configurable wrap modes and zero steady-state allocations.
/// </summary>
public sealed class FloatCurve
{
    private Keyframe<float>[] _keys;
    private int _count;

    /// <summary>Gets the number of keyframes currently stored in this curve.</summary>
    public int KeyCount => _count;

    /// <summary>Gets a read-only view of the sorted keyframes in this curve.</summary>
    public ReadOnlySpan<Keyframe<float>> Keys => _keys.AsSpan(0, _count);

    /// <summary>Gets the end time of the curve in seconds, or <c>0</c> if empty.</summary>
    public float Duration => _count > 0 ? MathF.Max(0f, _keys[_count - 1].Time) : 0f;

    /// <summary>Gets or sets the wrap behavior applied when sampling before the first keyframe.</summary>
    public CurveWrapMode PreWrap { get; set; } = CurveWrapMode.Clamp;

    /// <summary>Gets or sets the wrap behavior applied when sampling after the last keyframe.</summary>
    public CurveWrapMode PostWrap { get; set; } = CurveWrapMode.Clamp;

    /// <summary>Initializes an empty <see cref="FloatCurve"/>.</summary>
    public FloatCurve()
    {
        _keys = [];
    }

    /// <summary>Initializes a <see cref="FloatCurve"/> from <paramref name="keys"/>, sorting them by time.</summary>
    /// <param name="keys">Initial keyframes.</param>
    /// <param name="preWrap">Wrap mode before the first keyframe.</param>
    /// <param name="postWrap">Wrap mode after the last keyframe.</param>
    public FloatCurve(
        ReadOnlySpan<Keyframe<float>> keys,
        CurveWrapMode preWrap = CurveWrapMode.Clamp,
        CurveWrapMode postWrap = CurveWrapMode.Clamp)
    {
        PreWrap = preWrap;
        PostWrap = postWrap;
        _count = keys.Length;
        _keys = _count > 0 ? keys.ToArray() : [];
        if (_count > 1)
        {
            CurveMath.SortByTime(_keys, _count);
        }
    }

    /// <summary>Adds a keyframe while keeping the curve sorted by time.</summary>
    /// <param name="key">Keyframe to insert.</param>
    public void AddKey(Keyframe<float> key) => CurveMath.InsertSorted(ref _keys, ref _count, key);

    /// <summary>Adds a keyframe with zero tangents while keeping the curve sorted by time.</summary>
    /// <param name="time">Time position in seconds.</param>
    /// <param name="value">Scalar value at <paramref name="time"/>.</param>
    /// <param name="interpolation">Interpolation mode for the outgoing segment.</param>
    public void AddKey(float time, float value, CurveInterpolationMode interpolation = CurveInterpolationMode.Linear) =>
        CurveMath.InsertSorted(ref _keys, ref _count, new Keyframe<float>(time, value, 0f, 0f, interpolation));

    /// <summary>Removes all keyframes from this curve.</summary>
    public void Clear() => _count = 0;

    /// <summary>Evaluates the curve at <paramref name="time"/> with zero managed allocations.</summary>
    /// <param name="time">Sample time in seconds.</param>
    /// <returns>The evaluated scalar value.</returns>
    public float Evaluate(float time)
    {
        if (_count == 0)
        {
            return 0f;
        }

        if (_count == 1)
        {
            return _keys[0].Value;
        }

        float startTime = _keys[0].Time;
        float endTime = _keys[_count - 1].Time;

        if (time <= startTime && PreWrap == CurveWrapMode.Clamp)
        {
            return _keys[0].Value;
        }

        if (time >= endTime && PostWrap == CurveWrapMode.Clamp)
        {
            return _keys[_count - 1].Value;
        }

        float wrapped = CurveMath.WrapTime(time, startTime, endTime, PreWrap, PostWrap);
        int idx = CurveMath.FindSegmentIndex(_keys, _count, wrapped);
        Keyframe<float> k0 = _keys[idx];
        Keyframe<float> k1 = _keys[idx + 1];

        float dt = k1.Time - k0.Time;
        if (dt <= 1e-6f || k0.Interpolation == CurveInterpolationMode.Step)
        {
            return k0.Value;
        }

        float u = Math.Clamp((wrapped - k0.Time) / dt, 0f, 1f);
        return k0.Interpolation == CurveInterpolationMode.CubicHermite
            ? SplineMath.Hermite(k0.Value, k0.OutTangent * dt, k1.Value, k1.InTangent * dt, u)
            : k0.Value + ((k1.Value - k0.Value) * u);
    }
}
