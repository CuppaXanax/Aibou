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

    /// <summary>
    /// Principled/character material response mode scalar (0 standard, 1 coat, 2 fabric, 3 anisotropy, 4 thin transmission,
    /// 5 iridescence, 6 skin, 7 eye/cornea, 8 hair/fiber, 9 stylized ramp, 11 layered physical).
    /// </summary>
    public const string PrincipledMode = "principledMode";

    /// <summary>
    /// Blend weight in [0, 1] from standard PBR to the selected principled/character response.
    /// </summary>
    public const string PrincipledWeight = "principledWeight";

    /// <summary>
    /// Non-negative optical thickness in metres for transmission and subsurface attenuation.
    /// </summary>
    public const string PrincipledThickness = "principledThickness";

    /// <summary>
    /// Thin-film thickness in nanometres for iridescence, in [0, 2000].
    /// </summary>
    public const string PrincipledFilmNm = "principledFilmNm";

    /// <summary>Layered coat weight.</summary>
    public const string PhysicalCoat = "physicalCoat";
    /// <summary>Layered coat roughness.</summary>
    public const string PhysicalCoatRoughness = "physicalCoatRoughness";
    /// <summary>Layered coat IOR.</summary>
    public const string PhysicalCoatIor = "physicalCoatIor";
    /// <summary>Signed substrate anisotropy.</summary>
    public const string PhysicalAnisotropy = "physicalAnisotropy";
    /// <summary>Tangent rotation in radians.</summary>
    public const string PhysicalRotation = "physicalRotation";
    /// <summary>Charlie sheen weight.</summary>
    public const string PhysicalSheen = "physicalSheen";
    /// <summary>Dielectric transmission fraction.</summary>
    public const string PhysicalTransmission = "physicalTransmission";
    /// <summary>RGB attenuation coefficient per metre.</summary>
    public const string PhysicalAbsorption = "physicalAbsorption";
    /// <summary>Interference weight.</summary>
    public const string PhysicalIridescence = "physicalIridescence";
    /// <summary>Thin film IOR.</summary>
    public const string PhysicalFilmIor = "physicalFilmIor";

    /// <summary>
    /// Skin diffusion profile preset scalar: 0 custom/default, 1 caucasian, 2 warm, 3 deep, 4 stylized.
    /// </summary>
    public const string SkinProfile = "skinProfile";

    /// <summary>
    /// Skin per-channel diffusion radii in millimetres (RGB) and falloff exponent (W).
    /// </summary>
    public const string SkinDiffusionRadius = "skinDiffusionRadius";

    /// <summary>
    /// Skin subsurface scatter color (RGB) and scatter strength (W).
    /// </summary>
    public const string SkinScatterColor = "skinScatterColor";

    /// <summary>
    /// Perceptual roughness of the secondary broad/pore skin specular lobe in [0.04, 1].
    /// </summary>
    public const string SkinDualLobeRoughness = "skinDualLobeRoughness";

    /// <summary>
    /// Blend weight of the secondary skin specular lobe in [0, 1].
    /// </summary>
    public const string SkinDualLobeWeight = "skinDualLobeWeight";

    /// <summary>
    /// Back-lit skin transmission strength in [0, 4].
    /// </summary>
    public const string SkinTransmission = "skinTransmission";

    /// <summary>
    /// Index of refraction of the eye cornea in [1.0, 2.0] (human cornea ~1.376).
    /// </summary>
    public const string EyeCorneaIor = "eyeCorneaIor";

    /// <summary>
    /// Normalized recessed depth of the iris behind the cornea in [0, 1].
    /// </summary>
    public const string EyeIrisDepth = "eyeIrisDepth";

    /// <summary>
    /// Limbus ring darkening strength in [0, 1].
    /// </summary>
    public const string EyeLimbusDarkening = "eyeLimbusDarkening";

    /// <summary>
    /// Corneal wet-layer specular roughness in [0.02, 0.5].
    /// </summary>
    public const string EyeCorneaRoughness = "eyeCorneaRoughness";

    /// <summary>
    /// Iris pigment tint (RGB) and iris caustics strength (W).
    /// </summary>
    public const string EyeIrisColor = "eyeIrisColor";

    /// <summary>
    /// Hair cuticle scale tilt shift in radians, in [-0.35, 0.35].
    /// </summary>
    public const string HairCuticleShift = "hairCuticleShift";

    /// <summary>
    /// Hair forward fiber transmission (TT) strength in [0, 4].
    /// </summary>
    public const string HairTransmission = "hairTransmission";

    /// <summary>
    /// Secondary internal fiber reflection (TRT) tint (RGB) and strength (W).
    /// </summary>
    public const string HairSecondaryTint = "hairSecondaryTint";

    /// <summary>
    /// Dual-scattering / fiber self-shadowing attenuation strength in [0, 1].
    /// </summary>
    public const string HairSelfShadowStrength = "hairSelfShadowStrength";

    /// <summary>
    /// Longitudinal fiber roughness along the hair strand in [0.04, 1].
    /// </summary>
    public const string HairLongitudinalRoughness = "hairLongitudinalRoughness";

    /// <summary>
    /// Azimuthal fiber roughness around the hair strand cross-section in [0.04, 1].
    /// </summary>
    public const string HairAzimuthalRoughness = "hairAzimuthalRoughness";

    /// <summary>
    /// Fabric sheen tint (RGB) and retroreflective intensity (W).
    /// </summary>
    public const string FabricSheenColor = "fabricSheenColor";

    /// <summary>
    /// Fabric Charlie-sheen perceptual roughness in [0.1, 1].
    /// </summary>
    public const string FabricSheenRoughness = "fabricSheenRoughness";

    /// <summary>
    /// Fabric terminator subsurface wrap amount in [0, 1].
    /// </summary>
    public const string FabricSubsurfaceWrap = "fabricSubsurfaceWrap";

    /// <summary>
    /// Fabric thin-cloth back-lit transmission strength in [0, 2].
    /// </summary>
    public const string FabricTransmission = "fabricTransmission";

    /// <summary>
    /// Character art-directed rim tint (RGB) and rim boost (W).
    /// </summary>
    public const string CharacterRimColor = "characterRimColor";

    /// <summary>
    /// Character back-lit transmission/rim boost multiplier in [0, 4].
    /// </summary>
    public const string CharacterBacklightBoost = "characterBacklightBoost";

    /// <summary>
    /// Character indirect (IBL/SH/GI) irradiance scale in [0, 4]; 1 preserves physical indirect energy.
    /// </summary>
    public const string CharacterIndirectScale = "characterIndirectScale";

    /// <summary>
    /// Character shadow lift/tint color (RGB) and tint weight (W in [0, 1]).
    /// </summary>
    public const string CharacterShadowTint = "characterShadowTint";
}
