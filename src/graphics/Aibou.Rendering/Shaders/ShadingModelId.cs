namespace Aibou.Rendering.Shaders;

/// <summary>
/// Identifies the mutually exclusive surface shading model encoded in a <see cref="ShaderPermutationKey"/>.
/// </summary>
public enum ShadingModelId : byte
{
    /// <summary>
    /// Physically based metallic-roughness shading.
    /// </summary>
    Pbr = 0,

    /// <summary>
    /// Stylized toon shading with shade color ramp and Fresnel rim lighting.
    /// </summary>
    MToon = 1,

    /// <summary>
    /// Unlit shading that outputs base color and emissive directly without lighting evaluation.
    /// </summary>
    Unlit = 2,

    /// <summary>
    /// Custom user-authored surface shading model.
    /// </summary>
    Custom = 3
}
