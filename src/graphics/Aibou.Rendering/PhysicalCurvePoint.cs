using System.Text.Json.Serialization;

namespace Aibou.Rendering;

/// <summary>Serializable control point for a channel tone curve in normalized linear values.</summary>
public readonly struct PhysicalCurvePoint
{
    /// <summary>Creates a curve point.</summary>
    [JsonConstructor]
    public PhysicalCurvePoint(float input, float output)
    {
        Input = input;
        Output = output;
    }

    /// <summary>Curve input.</summary>
    public float Input { get; }
    /// <summary>Curve output.</summary>
    public float Output { get; }
}
