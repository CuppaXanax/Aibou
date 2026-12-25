using System.Numerics;

namespace Aibou.Rendering;

/// <summary>
/// Describes an omnidirectional point light with optional six-face local shadows.
/// </summary>
public struct PointLight
{
    /// <summary>The position; metres in physical mode.</summary>
    public Vector3 Position;
    /// <summary>The range; metres in physical mode.</summary>
    public float Range;
    /// <summary>The linear RGB color, used as chromaticity and normalized to unit Y in physical mode.</summary>
    public Vector3 Color;
    /// <summary>The intensity; candela in physical mode and the existing artistic scale in legacy mode.</summary>
    public float Intensity;
    /// <summary>The photometric profile; physical intensity is luminous intensity in candela.</summary>
    public LightPhotometryMode PhotometryMode;
    /// <summary>Color temperature from 1000 K through 25000 K; zero uses <see cref="Color"/> in physical mode.</summary>
    public float ColorTemperatureKelvin;
    /// <summary>The finite source radius in metres (at least 1e-18) used to clamp physical inverse-square falloff.</summary>
    public float SourceRadiusMeters;
    /// <summary>Applies a separate smooth range fade to physical attenuation.</summary>
    public bool UseRangeAttenuation;
    /// <summary>Requests six atlas tiles when point shadows are enabled.</summary>
    public bool CastShadows;
    /// <summary>World-space shadow bias; zero selects the default.</summary>
    public float ShadowBias;
    /// <summary>Receiver groups illuminated by this light. Zero illuminates all groups.</summary>
    public ushort LightLinkMask;
    /// <summary>Optional relative angular intensity distribution, with the polar axis pointing down.</summary>
    public LightProfile? IesProfile;

    /// <summary>
    /// Creates a point light with the specified position, range, color, and luminous intensity.
    /// </summary>
    public static PointLight Create(Vector3 position, float range, Vector3 color, float intensity = 1.0f) => new()
    {
        Position = position,
        Range = range,
        Color = color,
        Intensity = intensity
    };
}
