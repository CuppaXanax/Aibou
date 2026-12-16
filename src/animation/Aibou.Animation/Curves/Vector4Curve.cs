using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Animation.Curves;

/// <summary>
/// A sorted <see cref="Vector4"/> keyframe curve (useful for RGBA colors, shader parameters, and 4D tracks)
/// supporting <see cref="CurveInterpolationMode.Step"/>, <see cref="CurveInterpolationMode.Linear"/>, and
/// <see cref="CurveInterpolationMode.CubicHermite"/> evaluation with zero steady-state allocations.
/// </summary>
public sealed class Vector4Curve
{
    private Keyframe<Vector4>[] _keys;
    private int _count;

    /// <summary>Gets the number of keyframes currently stored in this curve.</summary>
    public int KeyCount => _count;

    /// <summary>Gets a read-only view of the sorted keyframes in this curve.</summary>
    public ReadOnlySpan<Keyframe<Vector4>> Keys => _keys.AsSpan(0, _count);

    /// <summary>Gets the end time of the curve in seconds, or <c>0</c> if empty.</summary>
    public float Duration => _count > 0 ? MathF.Max(0f, _keys[_count - 1].Time) : 0f;

    /// <summary>Gets or sets the wrap behavior applied when sampling before the first keyframe.</summary>
    public CurveWrapMode PreWrap { get; set; } = CurveWrapMode.Clamp;

    /// <summary>Gets or sets the wrap behavior applied when sampling after the last keyframe.</summary>
    public CurveWrapMode PostWrap { get; set; } = CurveWrapMode.Clamp;

    /// <summary>Initializes an empty <see cref="Vector4Curve"/>.</summary>
    public Vector4Curve()
    {
        _keys = [];
    }

    /// <summary>Initializes a <see cref="Vector4Curve"/> from <paramref name="keys"/>, sorting them by time.</summary>
    /// <param name="keys">Initial keyframes.</param>
    /// <param name="preWrap">Wrap mode before the first keyframe.</param>
    /// <param name="postWrap">Wrap mode after the last keyframe.</param>
    public Vector4Curve(
        ReadOnlySpan<Keyframe<Vector4>> keys,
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
    public void AddKey(Keyframe<Vector4> key) => CurveMath.InsertSorted(ref _keys, ref _count, key);

    /// <summary>Adds a keyframe with zero tangents while keeping the curve sorted by time.</summary>
    /// <param name="time">Time position in seconds.</param>
    /// <param name="value">4D vector value at <paramref name="time"/>.</param>
    /// <param name="interpolation">Interpolation mode for the outgoing segment.</param>
    public void AddKey(float time, Vector4 value, CurveInterpolationMode interpolation = CurveInterpolationMode.Linear) =>
        CurveMath.InsertSorted(ref _keys, ref _count, new Keyframe<Vector4>(time, value, Vector4.Zero, Vector4.Zero, interpolation));

    /// <summary>Removes all keyframes from this curve.</summary>
    public void Clear() => _count = 0;

    /// <summary>Evaluates the curve at <paramref name="time"/> with zero managed allocations.</summary>
    /// <param name="time">Sample time in seconds.</param>
    /// <returns>The evaluated <see cref="Vector4"/> value.</returns>
    public Vector4 Evaluate(float time)
    {
        if (_count == 0)
        {
            return Vector4.Zero;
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
        Keyframe<Vector4> k0 = _keys[idx];
        Keyframe<Vector4> k1 = _keys[idx + 1];

        float dt = k1.Time - k0.Time;
        if (dt <= 1e-6f || k0.Interpolation == CurveInterpolationMode.Step)
        {
            return k0.Value;
        }

        float u = Math.Clamp((wrapped - k0.Time) / dt, 0f, 1f);
        if (k0.Interpolation == CurveInterpolationMode.CubicHermite)
        {
            Vector4 m0 = k0.OutTangent * dt;
            Vector4 m1 = k1.InTangent * dt;
            return new Vector4(
                SplineMath.Hermite(k0.Value.X, m0.X, k1.Value.X, m1.X, u),
                SplineMath.Hermite(k0.Value.Y, m0.Y, k1.Value.Y, m1.Y, u),
                SplineMath.Hermite(k0.Value.Z, m0.Z, k1.Value.Z, m1.Z, u),
                SplineMath.Hermite(k0.Value.W, m0.W, k1.Value.W, m1.W, u));
        }

        return Vector4.Lerp(k0.Value, k1.Value, u);
    }
}
