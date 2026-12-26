using System.Numerics;

namespace Aibou.Rendering;

/// <summary>Serializable lift/gamma/gain, channel-mixer, curve, and selective-grade controls.</summary>
public sealed class PhysicalColorGrade
{
    /// <summary>Black lift. Zero is neutral.</summary>
    public Vector3 Lift { get; set; }
    /// <summary>Per-channel gamma exponent. One is neutral.</summary>
    public Vector3 Gamma { get; set; } = Vector3.One;
    /// <summary>Per-channel gain. One is neutral.</summary>
    public Vector3 Gain { get; set; } = Vector3.One;
    /// <summary>RGB coefficients used to produce the output red channel.</summary>
    public Vector3 RedMixer { get; set; } = new(1f, 0f, 0f);
    /// <summary>RGB coefficients used to produce the output green channel.</summary>
    public Vector3 GreenMixer { get; set; } = new(0f, 1f, 0f);
    /// <summary>RGB coefficients used to produce the output blue channel.</summary>
    public Vector3 BlueMixer { get; set; } = new(0f, 0f, 1f);
    /// <summary>Contrast around middle gray. One is neutral.</summary>
    public float Contrast { get; set; } = 1f;
    /// <summary>Saturation multiplier. One is neutral.</summary>
    public float Saturation { get; set; } = 1f;
    /// <summary>Optional ordered, piecewise-linear RGB curves. Empty preserves the input.</summary>
    public PhysicalCurvePoint[] RedCurve { get; set; } = [];
    /// <summary>Optional ordered, piecewise-linear green curve. Empty preserves the input.</summary>
    public PhysicalCurvePoint[] GreenCurve { get; set; } = [];
    /// <summary>Optional ordered, piecewise-linear blue curve. Empty preserves the input.</summary>
    public PhysicalCurvePoint[] BlueCurve { get; set; } = [];
    /// <summary>Optional hue-selective corrections, evaluated in list order.</summary>
    public PhysicalSelectiveGrade[] SelectiveGrades { get; set; } = [];

    /// <summary>Applies the grade to one linear-light RGB value.</summary>
    public Vector3 Apply(Vector3 color)
    {
        Validate();
        return ApplyValidated(color);
    }

    internal Vector3 ApplyValidated(Vector3 color)
    {
        color = Vector3.Max(color, Vector3.Zero);
        color = (color + Lift) * Gain;
        color = new Vector3(
            MathF.Pow(MathF.Max(color.X, 0f), 1f / Gamma.X),
            MathF.Pow(MathF.Max(color.Y, 0f), 1f / Gamma.Y),
            MathF.Pow(MathF.Max(color.Z, 0f), 1f / Gamma.Z));
        color = new Vector3(Vector3.Dot(color, RedMixer), Vector3.Dot(color, GreenMixer),
            Vector3.Dot(color, BlueMixer));
        color = (color - new Vector3(0.18f)) * Contrast + new Vector3(0.18f);
        float luma = Vector3.Dot(color, new Vector3(0.2126f, 0.7152f, 0.0722f));
        color = Vector3.Lerp(new Vector3(luma), color, Saturation);
        color = new Vector3(EvaluateCurve(RedCurve, color.X), EvaluateCurve(GreenCurve, color.Y),
            EvaluateCurve(BlueCurve, color.Z));

        for (int i = 0; i < SelectiveGrades.Length; i++)
        {
            PhysicalSelectiveGrade selective = SelectiveGrades[i];
            float weight = GetSelectiveWeight(color, selective);
            Vector3 corrected = (color + selective.Offset) * selective.Multiplier;
            color = Vector3.Lerp(color, corrected, weight * selective.Amount);
        }
        return color;
    }

    /// <summary>Rejects non-finite or singular controls before runtime application.</summary>
    public void Validate()
    {
        ValidatePositive(Gamma, nameof(Gamma));
        ValidateFinite(Lift, nameof(Lift));
        ValidateFinite(Gain, nameof(Gain));
        ValidateFinite(RedMixer, nameof(RedMixer));
        ValidateFinite(GreenMixer, nameof(GreenMixer));
        ValidateFinite(BlueMixer, nameof(BlueMixer));
        if (!float.IsFinite(Contrast) || Contrast < 0f || !float.IsFinite(Saturation) || Saturation < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(Contrast), "Contrast and saturation must be finite and nonnegative.");
        }
        ValidateCurve(RedCurve, nameof(RedCurve));
        ValidateCurve(GreenCurve, nameof(GreenCurve));
        ValidateCurve(BlueCurve, nameof(BlueCurve));
        ArgumentNullException.ThrowIfNull(SelectiveGrades);
        foreach (PhysicalSelectiveGrade selective in SelectiveGrades)
        {
            ArgumentNullException.ThrowIfNull(selective);
            if (!float.IsFinite(selective.HueDegrees) || !float.IsFinite(selective.HueWidthDegrees) ||
                selective.HueWidthDegrees < 0f || selective.HueWidthDegrees > 180f ||
                !float.IsFinite(selective.MinimumSaturation) || !float.IsFinite(selective.MaximumSaturation) ||
                selective.MinimumSaturation < 0f || selective.MaximumSaturation > 1f ||
                selective.MinimumSaturation > selective.MaximumSaturation ||
                !float.IsFinite(selective.MinimumValue) || !float.IsFinite(selective.MaximumValue) ||
                selective.MinimumValue < 0f || selective.MaximumValue > 1f ||
                selective.MinimumValue > selective.MaximumValue ||
                !float.IsFinite(selective.Amount) || selective.Amount < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(SelectiveGrades), "Selective grade controls are outside their valid ranges.");
            }
            ValidateFinite(selective.Offset, nameof(SelectiveGrades));
            ValidateFinite(selective.Multiplier, nameof(SelectiveGrades));
        }
    }

    private static float GetSelectiveWeight(Vector3 color, PhysicalSelectiveGrade grade)
    {
        Vector3 clamped = Vector3.Clamp(color, Vector3.Zero, Vector3.One);
        float max = MathF.Max(clamped.X, MathF.Max(clamped.Y, clamped.Z));
        float min = MathF.Min(clamped.X, MathF.Min(clamped.Y, clamped.Z));
        float delta = max - min;
        float saturation = max <= 1e-6f ? 0f : delta / max;
        if (max < grade.MinimumValue || max > grade.MaximumValue ||
            saturation < grade.MinimumSaturation || saturation > grade.MaximumSaturation)
        {
            return 0f;
        }

        float hue = delta <= 1e-6f ? 0f
            : max == clamped.X ? 60f * (((clamped.Y - clamped.Z) / delta) % 6f)
            : max == clamped.Y ? 60f * ((clamped.Z - clamped.X) / delta + 2f)
            : 60f * ((clamped.X - clamped.Y) / delta + 4f);
        hue = (hue + 360f) % 360f;
        float distance = MathF.Abs(((hue - grade.HueDegrees + 540f) % 360f) - 180f);
        return distance <= grade.HueWidthDegrees ? 1f : 0f;
    }

    private static float EvaluateCurve(PhysicalCurvePoint[] curve, float value)
    {
        if (curve.Length == 0)
        {
            return value;
        }
        if (value <= curve[0].Input)
        {
            return curve[0].Output;
        }
        for (int i = 1; i < curve.Length; i++)
        {
            PhysicalCurvePoint right = curve[i];
            if (value <= right.Input)
            {
                PhysicalCurvePoint left = curve[i - 1];
                float t = (value - left.Input) / (right.Input - left.Input);
                return float.Lerp(left.Output, right.Output, t);
            }
        }
        return curve[^1].Output;
    }

    private static void ValidateCurve(PhysicalCurvePoint[] curve, string name)
    {
        ArgumentNullException.ThrowIfNull(curve);
        for (int i = 0; i < curve.Length; i++)
        {
            if (!float.IsFinite(curve[i].Input) || !float.IsFinite(curve[i].Output) ||
                i > 0 && curve[i].Input <= curve[i - 1].Input)
            {
                throw new ArgumentOutOfRangeException(name, "Curve points must be finite and have strictly increasing input values.");
            }
        }
    }

    private static void ValidateFinite(Vector3 value, string name)
    {
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
        {
            throw new ArgumentOutOfRangeException(name, "Color grade values must be finite.");
        }
    }

    private static void ValidatePositive(Vector3 value, string name)
    {
        ValidateFinite(value, name);
        if (value.X <= 0f || value.Y <= 0f || value.Z <= 0f)
        {
            throw new ArgumentOutOfRangeException(name, "Gamma exponents must be finite and positive.");
        }
    }
}
