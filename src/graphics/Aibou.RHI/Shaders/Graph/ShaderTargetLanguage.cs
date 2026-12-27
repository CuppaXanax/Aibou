namespace Aibou.RHI.Shaders.Graph;

/// <summary>
/// Identifies the shading language emitted by <see cref="ShaderGraphCompiler"/>.
/// </summary>
public enum ShaderTargetLanguage : byte
{
    /// <summary>
    /// High-Level Shading Language (HLSL).
    /// </summary>
    Hlsl = 0,

    /// <summary>
    /// WGSL shading language.
    /// </summary>
    Wgsl = 1
}
