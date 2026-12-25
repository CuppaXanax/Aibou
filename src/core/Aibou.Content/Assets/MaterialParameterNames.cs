namespace Aibou.Content.Assets;

/// <summary>
/// Names of the built-in material parameters and texture slots.
/// </summary>
public static class MaterialParameterNames
{
    /// <summary>
    /// Base color parameter and texture.
    /// </summary>
    public const string BaseColor = "baseColor";
    /// <summary>
    /// Metallic factor.
    /// </summary>
    public const string Metallic = "metallic";
    /// <summary>
    /// Roughness factor.
    /// </summary>
    public const string Roughness = "roughness";
    /// <summary>
    /// Normal scale.
    /// </summary>
    public const string NormalScale = "normalScale";
    /// <summary>
    /// Occlusion strength.
    /// </summary>
    public const string OcclusionStrength = "occlusionStrength";
    /// <summary>
    /// Emissive color and texture.
    /// </summary>
    public const string Emissive = "emissive";
    /// <summary>
    /// Emissive intensity.
    /// </summary>
    public const string EmissiveStrength = "emissiveStrength";
    /// <summary>
    /// Toon shade color.
    /// </summary>
    public const string ShadeColor = "shadeColor";
    /// <summary>
    /// Toon shade shift.
    /// </summary>
    public const string ShadeShift = "shadeShift";
    /// <summary>
    /// Toon ramp sharpness.
    /// </summary>
    public const string Toony = "toony";
    /// <summary>
    /// Rim color.
    /// </summary>
    public const string RimColor = "rimColor";
    /// <summary>
    /// Rim power.
    /// </summary>
    public const string RimPower = "rimPower";
    /// <summary>
    /// Outline width.
    /// </summary>
    public const string OutlineWidth = "outlineWidth";
    /// <summary>
    /// Minimum on-screen width, in render-target pixels, of a nonzero inverted-hull outline; zero (the default) keeps the
    /// world-space width only.
    /// </summary>
    public const string OutlineMinPixelWidth = "outlineMinPixelWidth";
    /// <summary>
    /// Outline ink color.
    /// </summary>
    public const string OutlineColor = "outlineColor";
    /// <summary>
    /// Normal map texture.
    /// </summary>
    public const string Normal = "normal";
    /// <summary>
    /// Metallic-roughness map texture.
    /// </summary>
    public const string MetalRough = "metalRough";
    /// <summary>
    /// Occlusion map texture.
    /// </summary>
    public const string Occlusion = "occlusion";
    /// <summary>
    /// Toon ramp texture.
    /// </summary>
    public const string Ramp = "ramp";
    /// <summary>
    /// Illustration lighting map.
    /// </summary>
    public const string Ilm = "ilm";
    /// <summary>
    /// Face shadow distance field.
    /// </summary>
    public const string SdfFace = "sdfFace";
    /// <summary>
    /// First custom Float4 parameter row or texture slot.
    /// </summary>
    public const string Custom0 = "custom0";
    /// <summary>
    /// Second custom Float4 parameter row.
    /// </summary>
    public const string Custom1 = "custom1";
    /// <summary>
    /// Third custom Float4 parameter row.
    /// </summary>
    public const string Custom2 = "custom2";
    /// <summary>
    /// Fourth custom Float4 parameter row.
    /// </summary>
    public const string Custom3 = "custom3";
    /// <summary>
    /// MToon lighting mode scalar: 0 lit (default), 1 unlit, 2 wrap/transmission subsurface, 3 diffusion-profile subsurface.
    /// </summary>
    public const string ToonLighting = "toonLighting";
    /// <summary>
    /// Exposure multiplier of the scene-light-independent MToon unlit mode.
    /// </summary>
    public const string ToonUnlitExposure = "toonUnlitExposure";
    /// <summary>
    /// Amount of view-keyed shade banding in the MToon unlit mode, from 0 (flat) to 1.
    /// </summary>
    public const string ToonUnlitShade = "toonUnlitShade";
    /// <summary>
    /// Toon diffusion profile preset scalar: 0 skin, 1 wax, 2 jade, 3 fur. Explicit subsurface values override the preset.
    /// </summary>
    public const string SubsurfaceProfile = "subsurfaceProfile";
    /// <summary>
    /// Subsurface scatter color (RGB) vector.
    /// </summary>
    public const string SubsurfaceColor = "subsurfaceColor";
    /// <summary>
    /// Strength of the scattered terminator band.
    /// </summary>
    public const string SubsurfaceStrength = "subsurfaceStrength";
    /// <summary>
    /// Normalized material thickness in [0, 1]; thicker surfaces transmit less light.
    /// </summary>
    public const string SubsurfaceThickness = "subsurfaceThickness";
    /// <summary>
    /// Terminator wrap width of the wrap subsurface mode, in [0, 1].
    /// </summary>
    public const string SubsurfaceWrap = "subsurfaceWrap";
    /// <summary>
    /// Strength of back-lit transmission.
    /// </summary>
    public const string SubsurfaceTransmission = "subsurfaceTransmission";
    /// <summary>
    /// Exponent focusing the back-lit transmission lobe around the light direction.
    /// </summary>
    public const string SubsurfaceFocus = "subsurfaceFocus";
    /// <summary>
    /// Normal distortion of the transmission direction, in [0, 1].
    /// </summary>
    public const string SubsurfaceDistortion = "subsurfaceDistortion";
    /// <summary>
    /// World-space depth in metres toward the light where transmitted light enters and its shadow is sampled.
    /// </summary>
    public const string SubsurfaceDepth = "subsurfaceDepth";
    /// <summary>
    /// Per-channel diffusion radii in millimetres (RGB) and the profile falloff exponent (W).
    /// </summary>
    public const string SubsurfaceRadius = "subsurfaceRadius";
}
