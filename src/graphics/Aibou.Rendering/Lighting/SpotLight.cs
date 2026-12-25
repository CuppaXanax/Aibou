using System.Numerics;

namespace Aibou.Rendering;

/// <summary>
/// Describes a directional cone spot light evaluated during forward shading with optional local shadow atlas casting.
/// </summary>
public struct SpotLight
{
    /// <summary>The position; metres in physical mode.</summary>
    public Vector3 Position;
    /// <summary>The range; metres in physical mode.</summary>
    public float Range;
    /// <summary>The direction away from the source; physical mode requires a finite non-zero vector.</summary>
    public Vector3 Direction;
    /// <summary>The inner cos angle.</summary>
    public float InnerCosAngle;
    /// <summary>The linear RGB color, used as chromaticity and normalized to unit Y in physical mode.</summary>
    public Vector3 Color;
    /// <summary>The peak intensity; candela in physical mode and the existing artistic scale in legacy mode.</summary>
    public float Intensity;
    /// <summary>The photometric profile; physical intensity is peak luminous intensity in candela.</summary>
    public LightPhotometryMode PhotometryMode;
    /// <summary>Color temperature from 1000 K through 25000 K; zero uses <see cref="Color"/> in physical mode.</summary>
    public float ColorTemperatureKelvin;
    /// <summary>The finite source radius in metres (at least 1e-18) used to clamp physical inverse-square falloff.</summary>
    public float SourceRadiusMeters;
    /// <summary>Applies a separate smooth range fade to physical attenuation.</summary>
    public bool UseRangeAttenuation;
    /// <summary>The outer cos angle.</summary>
    public float OuterCosAngle;
    /// <summary>Gets or sets a value indicating whether this spot light casts shadows into the local shadow atlas.</summary>
    public bool CastShadows;
    /// <summary>Gets or sets the depth bias applied when sampling this spot light's shadow tile. Zero uses the default bias.</summary>
    public float ShadowBias;
    /// <summary>Receiver groups illuminated by this light. Zero illuminates all groups.</summary>
    public ushort LightLinkMask;
    /// <summary>Optional linear monochrome pattern projected through the outer cone.</summary>
    public LightProfile? Cookie;
    /// <summary>Optional relative angular intensity distribution around the spot direction.</summary>
    public LightProfile? IesProfile;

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
