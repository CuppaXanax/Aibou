namespace Aibou.Rendering.Shaders.Graph;

/// <summary>
/// Identifies a built-in material parameter read by a <see cref="ShaderNodeKind.MaterialInput"/> node.
/// </summary>
public enum ShaderMaterialInput : byte
{
    /// <summary>
    /// The base color factor (<see cref="ShaderValueType.Float4"/>).
    /// </summary>
    BaseColor = 0,

    /// <summary>
    /// The emissive color multiplied by its strength (<see cref="ShaderValueType.Float3"/>).
    /// </summary>
    Emissive = 1,

    /// <summary>
    /// The alpha cutoff threshold (<see cref="ShaderValueType.Float"/>).
    /// </summary>
    AlphaCutoff = 2,

    /// <summary>
    /// The metallic factor (<see cref="ShaderValueType.Float"/>).
    /// </summary>
    Metallic = 3,

    /// <summary>
    /// The perceptual roughness factor (<see cref="ShaderValueType.Float"/>).
    /// </summary>
    Roughness = 4,

    /// <summary>
    /// The normal map strength; evaluates to 1 when the stored value is not positive (<see cref="ShaderValueType.Float"/>).
    /// </summary>
    NormalScale = 5,

    /// <summary>
    /// The ambient occlusion strength; evaluates to 1 when the stored value is not positive (<see cref="ShaderValueType.Float"/>).
    /// </summary>
    Occlusion = 6,

    /// <summary>
    /// The toon shade color (<see cref="ShaderValueType.Float3"/>).
    /// </summary>
    ShadeColor = 7,

    /// <summary>
    /// The toon rim color (<see cref="ShaderValueType.Float3"/>).
    /// </summary>
    RimColor = 8,

    /// <summary>
    /// The toon shading shift (<see cref="ShaderValueType.Float"/>).
    /// </summary>
    ShadeShift = 9,

    /// <summary>
    /// The toon shading toony factor (<see cref="ShaderValueType.Float"/>).
    /// </summary>
    Toony = 10,

    /// <summary>
    /// The toon rim Fresnel power (<see cref="ShaderValueType.Float"/>).
    /// </summary>
    RimPower = 11,

    /// <summary>
    /// The outline width (<see cref="ShaderValueType.Float"/>).
    /// </summary>
    OutlineWidth = 12
}
