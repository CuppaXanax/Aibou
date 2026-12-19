namespace Aibou.Rendering.Materials;

/// <summary>
/// Runtime-selectable shading profile applied to a scene instance's material through <see cref="MaterialProfileOverrides"/>.
/// </summary>
public enum MaterialRenderProfile
{
    /// <summary><c>Aibou/MToon</c> with <see cref="MaterialToonLighting.Unlit"/>: independent of scene lights.</summary>
    MToonUnlit = 0,

    /// <summary><c>Aibou/MToon</c> with <see cref="MaterialToonLighting.Lit"/>: the integrated toon model.</summary>
    MToonLit = 1,

    /// <summary><c>Aibou/MToon</c> with <see cref="MaterialToonLighting.Subsurface"/>: wrapped terminator and transmission.</summary>
    ToonSubsurface = 2,

    /// <summary><c>Aibou/MToon</c> with <see cref="MaterialToonLighting.SubsurfaceProfile"/>: per-channel diffusion profile.</summary>
    ToonSubsurfaceProfile = 3,

    /// <summary><c>Aibou/Standard</c> physically based metallic-roughness shading.</summary>
    Pbr = 4,

    /// <summary>A user template registered with <see cref="MaterialRegistry.RegisterTemplate"/> or the shader library.</summary>
    Custom = 5
}
