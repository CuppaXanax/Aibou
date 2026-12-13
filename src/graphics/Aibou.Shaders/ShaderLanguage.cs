namespace Aibou.Shaders;

/// <summary>
/// Identifies the language or binary format of a generated shader artifact.
/// </summary>
public enum ShaderLanguage
{
    /// <summary>
    /// High-Level Shading Language.
    /// </summary>
    Hlsl = 0,

    /// <summary>
    /// WGSL shading language.
    /// </summary>
    Wgsl = 1,
}
