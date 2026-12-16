using System.Numerics;
using Aibou.Animation.Blending;
using Aibou.Core.Math;

namespace Aibou.Animation.Curves;

/// <summary>
/// A sorted <see cref="Quaternion"/> keyframe curve using shortest-path <see cref="Quaternion.Slerp"/> for linear
/// segments and normalized cubic Hermite interpolation for smooth segments, with zero steady-state allocations.
/// </summary>
public sealed class QuaternionCurve
{
    private Keyframe<Quaternion>[] _keys;
    private int _count;

    /// <summary>Gets the number of keyframes currently stored in this curve.</summary>
    public int KeyCount => _count;

    /// <summary>Gets a read-only view of the sorted keyframes in this curve.</summary>
    public ReadOnlySpan<Keyframe<Quaternion>> Keys => _keys.AsSpan(0, _count);

    /// <summary>Gets the end time of the curve in seconds, or <c>0</c> if empty.</summary>
    public float Duration => _count > 0 ? MathF.Max(0f, _keys[_count - 1].Time) : 0f;

    /// <summary>Gets or sets the wrap behavior applied when sampling before the first keyframe.</summary>
    public CurveWrapMode PreWrap { get; set; } = CurveWrapMode.Clamp;

    /// <summary>Gets or sets the wrap behavior applied when sampling after the last keyframe.</summary>
    public CurveWrapMode PostWrap { get; set; } = CurveWrapMode.Clamp;

    /// <summary>Initializes an empty <see cref="QuaternionCurve"/>.</summary>
    public QuaternionCurve()
    {
        _keys = [];
    }

    /// <summary>Initializes a <see cref="QuaternionCurve"/> from <paramref name="keys"/>, sorting them by time.</summary>
    /// <param name="keys">Initial keyframes.</param>
    /// <param name="preWrap">Wrap mode before the first keyframe.</param>
    /// <param name="postWrap">Wrap mode after the last keyframe.</param>
    public QuaternionCurve(
        ReadOnlySpan<Keyframe<Quaternion>> keys,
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
    public void AddKey(Keyframe<Quaternion> key) => CurveMath.InsertSorted(ref _keys, ref _count, key);

    /// <summary>Adds a keyframe with zero tangents while keeping the curve sorted by time.</summary>
    /// <param name="time">Time position in seconds.</param>
    /// <param name="value">Rotation value at <paramref name="time"/>.</param>
    /// <param name="interpolation">Interpolation mode for the outgoing segment.</param>
    public void AddKey(float time, Quaternion value, CurveInterpolationMode interpolation = CurveInterpolationMode.Linear) =>
        CurveMath.InsertSorted(ref _keys, ref _count, new Keyframe<Quaternion>(time, value, default, default, interpolation));

    /// <summary>Removes all keyframes from this curve.</summary>
    public void Clear() => _count = 0;

    /// <summary>Evaluates the curve at <paramref name="time"/> with zero managed allocations.</summary>
    /// <param name="time">Sample time in seconds.</param>
    /// <returns>The evaluated unit <see cref="Quaternion"/>.</returns>
    public Quaternion Evaluate(float time)
    {
        if (_count == 0)
        {
            return Quaternion.Identity;
        }

        if (_count == 1)
        {
            return SkeletonPose.NormalizeOrIdentity(_keys[0].Value);
        }

        float startTime = _keys[0].Time;
        float endTime = _keys[_count - 1].Time;

        if (time <= startTime && PreWrap == CurveWrapMode.Clamp)
        {
            return SkeletonPose.NormalizeOrIdentity(_keys[0].Value);
        }

        if (time >= endTime && PostWrap == CurveWrapMode.Clamp)
        {
            return SkeletonPose.NormalizeOrIdentity(_keys[_count - 1].Value);
        }

        float wrapped = CurveMath.WrapTime(time, startTime, endTime, PreWrap, PostWrap);
        int idx = CurveMath.FindSegmentIndex(_keys, _count, wrapped);
        Keyframe<Quaternion> k0 = _keys[idx];
        Keyframe<Quaternion> k1 = _keys[idx + 1];

        Quaternion q0 = SkeletonPose.NormalizeOrIdentity(k0.Value);
        float dt = k1.Time - k0.Time;
        if (dt <= 1e-6f || k0.Interpolation == CurveInterpolationMode.Step)
        {
            return q0;
        }

        Quaternion q1 = SkeletonPose.NormalizeOrIdentity(k1.Value);
        if (Quaternion.Dot(q0, q1) < 0f)
        {
            q1 = -q1;
        }

        float u = Math.Clamp((wrapped - k0.Time) / dt, 0f, 1f);
        if (k0.Interpolation == CurveInterpolationMode.CubicHermite)
        {
            Quaternion m0 = k0.OutTangent * dt;
            Quaternion m1 = k1.InTangent * dt;
            var hermite = new Quaternion(
                SplineMath.Hermite(q0.X, m0.X, q1.X, m1.X, u),
                SplineMath.Hermite(q0.Y, m0.Y, q1.Y, m1.Y, u),
                SplineMath.Hermite(q0.Z, m0.Z, q1.Z, m1.Z, u),
                SplineMath.Hermite(q0.W, m0.W, q1.W, m1.W, u));
            return SkeletonPose.NormalizeOrIdentity(hermite);
        }

        return SkeletonPose.NormalizeOrIdentity(Quaternion.Slerp(q0, q1, u));
    }
}
