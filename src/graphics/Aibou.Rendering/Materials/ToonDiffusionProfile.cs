namespace Aibou.Rendering.Materials;

/// <summary>
/// Artist presets of per-channel diffusion radii used by <see cref="MaterialToonLighting.SubsurfaceProfile"/>.
/// </summary>
/// <remarks>
/// Radii are stylized: roughly ten times measured scattering distances so the scattered band reads at portrait scale.
/// </remarks>
public enum ToonDiffusionProfile
{
    /// <summary>Red scatters farthest, giving a warm terminator and red back-light.</summary>
    Skin = 0,

    /// <summary>Broad, nearly neutral diffusion with a soft warm bias.</summary>
    Wax = 1,

    /// <summary>Green-dominant diffusion for translucent stone and resin.</summary>
    Jade = 2,

    /// <summary>Blue scatters farthest, grouping cool blue-grey light past the terminator on pale fur or hair.</summary>
    Fur = 3
}
