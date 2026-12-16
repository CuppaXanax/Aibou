using System.Numerics;

namespace Aibou.Cinematics.Animation;

internal readonly struct SequenceValue
{
    private SequenceValue(SequenceTrackValueType type, float f, Vector2 v2, Vector3 v3, Vector4 v4, Quaternion q)
    {
        Type = type;
        Float = f;
        Vector2 = v2;
        Vector3 = v3;
        Vector4 = v4;
        Quaternion = q;
    }

    public SequenceTrackValueType Type { get; }
    public float Float { get; }
    public Vector2 Vector2 { get; }
    public Vector3 Vector3 { get; }
    public Vector4 Vector4 { get; }
    public Quaternion Quaternion { get; }

    public static SequenceValue From(float value) => new(SequenceTrackValueType.Float, value, default, default, default, default);
    public static SequenceValue From(Vector2 value) => new(SequenceTrackValueType.Vector2, default, value, default, default, default);
    public static SequenceValue From(Vector3 value) => new(SequenceTrackValueType.Vector3, default, default, value, default, default);
    public static SequenceValue From(Vector4 value) => new(SequenceTrackValueType.Vector4, default, default, default, value, default);
    public static SequenceValue From(Quaternion value)
    {
        float length = value.LengthSquared();
        return new(SequenceTrackValueType.Quaternion, default, default, default, default,
            float.IsFinite(length) && length > 1e-12f ? Quaternion.Normalize(value) : value);
    }

    public bool IsFinite() => Type switch
    {
        SequenceTrackValueType.Float => float.IsFinite(Float),
        SequenceTrackValueType.Vector2 => float.IsFinite(Vector2.X) && float.IsFinite(Vector2.Y),
        SequenceTrackValueType.Vector3 => float.IsFinite(Vector3.X) && float.IsFinite(Vector3.Y) && float.IsFinite(Vector3.Z),
        SequenceTrackValueType.Vector4 => float.IsFinite(Vector4.X) && float.IsFinite(Vector4.Y) && float.IsFinite(Vector4.Z) && float.IsFinite(Vector4.W),
        SequenceTrackValueType.Quaternion => float.IsFinite(Quaternion.X) && float.IsFinite(Quaternion.Y) &&
            float.IsFinite(Quaternion.Z) && float.IsFinite(Quaternion.W) && Quaternion.LengthSquared() > 1e-12f,
        _ => false
    };

    public static SequenceValue Blend(SequenceValue current, SequenceValue baseline, SequenceValue value, float weight, SequenceBlendMode mode)
    {
        if (current.Type != value.Type || baseline.Type != value.Type)
        {
            throw new InvalidOperationException("Sequence clips and bindings must have matching value types.");
        }

        return value.Type switch
        {
            SequenceTrackValueType.Float => From(mode == SequenceBlendMode.Override
                ? current.Float + (value.Float - current.Float) * weight
                : current.Float + (value.Float - baseline.Float) * weight),
            SequenceTrackValueType.Vector2 => From(mode == SequenceBlendMode.Override
                ? Vector2.Lerp(current.Vector2, value.Vector2, weight)
                : current.Vector2 + (value.Vector2 - baseline.Vector2) * weight),
            SequenceTrackValueType.Vector3 => From(mode == SequenceBlendMode.Override
                ? Vector3.Lerp(current.Vector3, value.Vector3, weight)
                : current.Vector3 + (value.Vector3 - baseline.Vector3) * weight),
            SequenceTrackValueType.Vector4 => From(mode == SequenceBlendMode.Override
                ? Vector4.Lerp(current.Vector4, value.Vector4, weight)
                : current.Vector4 + (value.Vector4 - baseline.Vector4) * weight),
            SequenceTrackValueType.Quaternion => BlendQuaternion(current.Quaternion, baseline.Quaternion, value.Quaternion, weight, mode),
            _ => throw new InvalidOperationException("Unknown sequence value type.")
        };
    }

    private static SequenceValue BlendQuaternion(Quaternion current, Quaternion baseline, Quaternion value, float weight, SequenceBlendMode mode)
    {
        if (mode == SequenceBlendMode.Override)
        {
            return From(Quaternion.Normalize(Quaternion.Slerp(current, value, weight)));
        }

        Quaternion delta = Quaternion.Normalize(Quaternion.Inverse(baseline) * value);
        Quaternion weightedDelta = Quaternion.Slerp(Quaternion.Identity, delta, weight);
        return From(Quaternion.Normalize(current * weightedDelta));
    }
}
