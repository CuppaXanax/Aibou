namespace Aibou.Rendering.Shaders.Graph;

/// <summary>
/// Identifies the shading language emitted by <see cref="ShaderGraphCompiler"/>.
/// </summary>
internal enum ShaderTargetLanguage : byte
{
    /// <summary>
    /// High-Level Shading Language for Direct3D 12.
    /// </summary>
    Hlsl = 0,

    /// <summary>
    /// WebGPU Shading Language.
    /// </summary>
    Wgsl = 1
}
