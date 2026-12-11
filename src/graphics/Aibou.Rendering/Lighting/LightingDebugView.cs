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
    SkyOnly = 5
}
