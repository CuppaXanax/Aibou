using System.Numerics;

namespace Aibou.Rendering;

/// <summary>Serializable hue-selective grade, with circular hue and bounded saturation/value ranges.</summary>
public sealed class PhysicalSelectiveGrade
{
    /// <summary>Center hue in degrees.</summary>
    public float HueDegrees { get; init; }
    /// <summary>Half-width of the selected hue range in degrees.</summary>
    public float HueWidthDegrees { get; init; } = 30f;
    /// <summary>Minimum saturation included in the selection.</summary>
    public float MinimumSaturation { get; init; }
    /// <summary>Maximum saturation included in the selection.</summary>
    public float MaximumSaturation { get; init; } = 1f;
    /// <summary>Minimum value included in the selection.</summary>
    public float MinimumValue { get; init; }
    /// <summary>Maximum value included in the selection.</summary>
    public float MaximumValue { get; init; } = 1f;
    /// <summary>Linear RGB offset for selected colors.</summary>
    public Vector3 Offset { get; init; }
    /// <summary>Linear RGB multiplier for selected colors.</summary>
    public Vector3 Multiplier { get; init; } = Vector3.One;
    /// <summary>Blend amount for this selective correction.</summary>
    public float Amount { get; init; } = 1f;
}
