namespace Aibou.Rendering.Shaders.Graph;

/// <summary>
/// Identifies an input of the <see cref="ShaderNodeKind.OutputSurface"/> node. The numeric value is the input index.
/// </summary>
public enum ShaderSurfaceField : byte
{
    /// <summary>
    /// Linear base color (<see cref="ShaderValueType.Float3"/>).
    /// </summary>
    BaseColor = 0,

    /// <summary>
    /// Opacity (<see cref="ShaderValueType.Float"/>).
    /// </summary>
    Alpha = 1,

    /// <summary>
    /// World-space shading normal (<see cref="ShaderValueType.Float3"/>).
    /// </summary>
    Normal = 2,

    /// <summary>
    /// Metallic factor (<see cref="ShaderValueType.Float"/>).
    /// </summary>
    Metallic = 3,

    /// <summary>
    /// Perceptual roughness (<see cref="ShaderValueType.Float"/>).
    /// </summary>
    Roughness = 4,

    /// <summary>
    /// Ambient occlusion (<see cref="ShaderValueType.Float"/>).
    /// </summary>
    Occlusion = 5,

    /// <summary>
    /// Emitted linear radiance (<see cref="ShaderValueType.Float3"/>).
    /// </summary>
    Emissive = 6,

    /// <summary>
    /// Toon shade color (<see cref="ShaderValueType.Float3"/>).
    /// </summary>
    ShadeColor = 7,

    /// <summary>
    /// Toon rim color (<see cref="ShaderValueType.Float3"/>).
    /// </summary>
    RimColor = 8
}
