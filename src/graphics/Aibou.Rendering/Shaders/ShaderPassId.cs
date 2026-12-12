namespace Aibou.Rendering.Shaders;

/// <summary>
/// Identifies the rendering pass for which a shader variant or pipeline state object is compiled.
/// </summary>
public enum ShaderPassId : byte
{
    /// <summary>
    /// Primary 4-MRT forward opaque/cutout geometry pass.
    /// </summary>
    ForwardMain = 0,

    /// <summary>
    /// Alpha-blended single-HDR-target transparent forward pass.
    /// </summary>
    Transparent = 1,

    /// <summary>
    /// Depth-only or alpha-tested directional shadow map caster pass.
    /// </summary>
    ShadowCaster = 2,

    /// <summary>
    /// Reflective shadow map caster pass writing albedo, normal, and world position targets.
    /// </summary>
    RsmCaster = 3,

    /// <summary>
    /// Mesh-shader forward geometry pass with compute fallback when mesh shaders are unavailable.
    /// </summary>
    MeshletForward = 4,

    /// <summary>
    /// Inverted-hull outline geometry pass.
    /// </summary>
    Outline = 5,

    /// <summary>Pre-shading linear view depth and depth-stencil pass.</summary>
    DepthPrePass = 6,

    /// <summary>
    /// Total number of defined shader pass identifiers.
    /// </summary>
    Count = 7
}
