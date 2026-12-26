namespace Aibou.Rendering.Lighting;

/// <summary>
/// Selects an optional diagnostic visualization mode for lighting, shadows, ambient occlusion, and indirect illumination.
/// </summary>
public enum LightingDebugView
{
    /// <summary>
    /// Renders the final lit scene with standard tone mapping.
    /// </summary>
    None = 0,

    /// <summary>
    /// Visualizes the active shadow cascade index per pixel (cascade 0=red, 1=green, 2=blue, 3=white).
    /// </summary>
    ShadowCascades = 1,

    /// <summary>
    /// Visualizes the directional shadow visibility factor in grayscale.
    /// </summary>
    ShadowFactor = 2,

    /// <summary>
    /// Visualizes the filtered screen-space ambient occlusion factor in grayscale.
    /// </summary>
    AmbientOcclusion = 3,

    /// <summary>
    /// Visualizes the indirect illumination buffer (sky IBL and probe GI) prior to direct lighting.
    /// </summary>
    IndirectOnly = 4,

    /// <summary>
    /// Visualizes the sky buffer directly.
    /// </summary>
    SkyOnly = 5,

    /// <summary>
    /// Visualizes the adaptive radiance probe cache contribution and cascade residency.
    /// </summary>
    GiRadianceCache = 6,

    /// <summary>
    /// Isolates glossy and specular reflection contributions.
    /// </summary>
    GiReflections = 7,

    /// <summary>
    /// Visualizes temporal history convergence weight (green = converged, red = freshly disoccluded).
    /// </summary>
    GiHistoryWeight = 8,

    /// <summary>
    /// Visualizes screen-space trace hits (green) versus offscreen GPU/BVH fallback hits (blue).
    /// </summary>
    GiScreenTraceFallback = 9,

    /// <summary>
    /// Isolates multi-bounce indirect lighting contribution separate from direct illumination.
    /// </summary>
    GiBounceContribution = 10
}
