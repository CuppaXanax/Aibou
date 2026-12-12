namespace Aibou.Rendering.Materials;

/// <summary>
/// Optional per-material NPR rendering features encoded in draw constants.
/// </summary>
[System.Flags]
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
    CrispRim = 1u << 2
}
