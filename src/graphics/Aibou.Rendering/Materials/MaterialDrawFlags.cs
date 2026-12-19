using System.Diagnostics.CodeAnalysis;

namespace Aibou.Rendering.Materials;

/// <summary>
/// Optional per-material NPR rendering features encoded in draw constants.
/// </summary>
[System.Flags]
[SuppressMessage("Usage", "CA2217:Do not mark enums with FlagsAttribute", Justification = "IlmLayoutMask reserves a 2-bit bitfield alongside single-bit feature flags.")]
public enum MaterialDrawFlags : uint
{
    /// <summary>
    /// No optional features.
    /// </summary>
    None = 0,

    /// <summary>
    /// Exclude indirect radiance from screen-space ambient occlusion.
    /// </summary>
    DisableSsao = 1u << 0,

    /// <summary>
    /// Enable the stylized anisotropic hair highlight.
    /// </summary>
    HairAnisotropicHighlight = 1u << 1,

    /// <summary>
    /// Enable a sharp view-space rim.
    /// </summary>
    CrispRim = 1u << 2,

    /// <summary>Quantize directional shadow visibility at the terminator.</summary>
    ThresholdShadows = 1u << 3,

    /// <summary>Use stepped local lighting instead of the PBR local-light BRDF.</summary>
    ToonLocalLights = 1u << 4,

    /// <summary>Use only the constant SH irradiance coefficient.</summary>
    FlatAmbient = 1u << 5,

    /// <summary>Exclude this material from screen-space outline detection.</summary>
    DisableScreenSpaceOutline = 1u << 6,

    /// <summary>Render the material into the hair depth mask.</summary>
    HairShadowCaster = 1u << 7,

    /// <summary>Shade the face using the screen-space hair depth mask.</summary>
    ReceiveHairShadow = 1u << 10,

    /// <summary>Draw eyes over the front bangs only, using the dedicated overlay opacity.</summary>
    EyesThroughHairOverlay = 1u << 11,

    /// <summary>Bits storing the selected <see cref="IlmChannelLayout"/>.</summary>
    IlmLayoutMask = 3u << 8,

    /// <summary>Bits storing the selected <see cref="MaterialToonLighting"/> mode of MToon materials.</summary>
    ToonLightingMask = 3u << 12
}
