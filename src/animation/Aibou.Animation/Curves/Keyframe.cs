namespace Aibou.Animation.Curves;

/// <summary>
/// Represents a single typed keyframe on a dimension-agnostic animation curve.
/// </summary>
/// <typeparam name="T">Unmanaged value type stored at this keyframe.</typeparam>
/// <param name="Time">Time position of the keyframe in seconds.</param>
/// <param name="Value">Value at <paramref name="Time"/>.</param>
/// <param name="InTangent">Incoming slope (derivative with respect to time) used for <see cref="CurveInterpolationMode.CubicHermite"/>.</param>
/// <param name="OutTangent">Outgoing slope (derivative with respect to time) used for <see cref="CurveInterpolationMode.CubicHermite"/>.</param>
/// <param name="Interpolation">Interpolation mode applied to the segment starting at this keyframe.</param>
public readonly record struct Keyframe<T>(
    float Time,
    T Value,
    T InTangent = default,
    T OutTangent = default,
    CurveInterpolationMode Interpolation = CurveInterpolationMode.Linear)
    where T : unmanaged;
