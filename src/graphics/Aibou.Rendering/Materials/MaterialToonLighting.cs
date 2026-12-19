namespace Aibou.Rendering.Materials;

/// <summary>
/// Selects how an <c>Aibou/MToon</c> material responds to light. The mode is a draw flag, so every mode shares the
/// MToon shader permutation and switching never compiles or cooks a new variant.
/// </summary>
public enum MaterialToonLighting : uint
{
    /// <summary>The integrated MToon model: stepped terminator, shade color, ramps, rim, ILM specular, and local lights.</summary>
    Lit = 0,

    /// <summary>
    /// Base and shade colors keyed to the view direction and scaled by <see cref="MaterialInstance.ToonUnlitExposure"/>;
    /// scene lights, shadows, ambient, rim, and specular are ignored.
    /// </summary>
    Unlit = 1,

    /// <summary>
    /// The lit model plus a wrapped, shadowed terminator scatter band and a stylized back-lit transmission lobe.
    /// </summary>
    Subsurface = 2,

    /// <summary>
    /// The lit model plus curvature-driven per-channel diffusion and Beer-Lambert transmission from a
    /// <see cref="ToonDiffusionProfile"/>.
    /// </summary>
    SubsurfaceProfile = 3
}
