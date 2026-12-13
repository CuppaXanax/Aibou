using System.Numerics;

namespace Aibou.Rendering;

/// <summary>
/// Describes a directional cone spot light evaluated during forward shading with optional local shadow atlas casting.
/// </summary>
public struct SpotLight
{
    /// <summary>The position.</summary>
    public Vector3 Position;
    /// <summary>The range.</summary>
    public float Range;
    /// <summary>The direction.</summary>
    public Vector3 Direction;
    /// <summary>The inner cos angle.</summary>
    public float InnerCosAngle;
    /// <summary>The color.</summary>
    public Vector3 Color;
    /// <summary>The intensity.</summary>
    public float Intensity;
    /// <summary>The outer cos angle.</summary>
    public float OuterCosAngle;
    /// <summary>Gets or sets a value indicating whether this spot light casts shadows into the local shadow atlas.</summary>
    public bool CastShadows;
    /// <summary>Gets or sets the depth bias applied when sampling this spot light's shadow tile. Zero uses the default bias.</summary>
    public float ShadowBias;

    /// <summary>
    /// Creates a spot light with the specified position, direction, range, cone angles in radians, color, and intensity.
    /// </summary>
    public static SpotLight Create(
        Vector3 position,
        Vector3 direction,
        float range,
        float innerAngleRadians,
        float outerAngleRadians,
        Vector3 color,
        float intensity = 1.0f) => new()
    {
        Position = position,
        Range = range,
        Direction = Vector3.Normalize(direction),
        InnerCosAngle = MathF.Cos(innerAngleRadians),
        OuterCosAngle = MathF.Cos(outerAngleRadians),
        Color = color,
        Intensity = intensity
    };
}
