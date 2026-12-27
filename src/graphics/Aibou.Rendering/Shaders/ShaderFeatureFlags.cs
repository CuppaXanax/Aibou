namespace Aibou.Rendering.Shaders;

/// <summary>
/// Identifies material and geometry shader features that control shader permutation compilation.
/// </summary>
[Flags]
public enum ShaderFeatureFlags : uint
{
    /// <summary>
    /// No optional shader features enabled.
    /// </summary>
    None = 0u,

    /// <summary>
    /// Enables skeletal vertex skinning using the bound bone matrix palette.
    /// </summary>
    Skinned = 1u << 0,

    /// <summary>
    /// Enables vertex morph target displacement.
    /// </summary>
    Morph = 1u << 1,

    /// <summary>
    /// Enables alpha-cutout fragment discard based on the material alpha cutoff threshold.
    /// </summary>
    AlphaTest = 1u << 2,

    /// <summary>
    /// Indicates a double-sided surface that flips back-facing normals during shading.
    /// </summary>
    DoubleSided = 1u << 3,

    /// <summary>
    /// Enables tangent-space normal mapping from the bound normal texture.
    /// </summary>
    NormalMap = 1u << 4,

    /// <summary>
    /// Enables emissive radiance contribution from the material emissive factor and optional emissive texture.
    /// </summary>
    Emissive = 1u << 5,

    /// <summary>
    /// Enables hardware instanced vertex transforms.
    /// </summary>
    Instanced = 1u << 6,

    /// <summary>
    /// Enables per-vertex color modulation.
    /// </summary>
    VertexColor = 1u << 7,

    /// <summary>
    /// Enables sampling metallic and roughness channels from a packed metallic-roughness texture.
    /// </summary>
    MetalRoughTex = 1u << 8,

    /// <summary>Forward metallic-roughness lighting without extended material lobes.</summary>
    StandardPbr = 1u << 9,

    /// <summary>All local lights are unlinked, unprofiled, unshadowed legacy points.</summary>
    SimplePoints = 1u << 10,

    /// <summary>Lit toon shading without unlit or subsurface modes.</summary>
    LitToon = 1u << 11,

    /// <summary>Emit the opaque material G-buffer for screen-space directional lighting.</summary>
    Deferred = 1u << 12
}
