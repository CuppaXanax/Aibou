namespace Aibou.Shaders;

/// <summary>
/// Identifies the shading languages available in a generated shader module.
/// </summary>
/// <remarks>
/// This enumeration supports a bitwise combination of its member values. Generated module target flags are derived from the
/// language artifacts that were successfully generated. Each flag corresponds to the bit position of its
/// <see cref="ShaderLanguage"/> value.
/// </remarks>
[Flags]
public enum ShaderTargets
{
    /// <summary>
    /// No target language. The generator emits no shader source.
    /// </summary>
    None = 0,

    /// <summary>
    /// High-Level Shading Language (HLSL).
    /// </summary>
    Hlsl = 1,

    /// <summary>
    /// WGSL shading language for explicit-binding backends.
    /// </summary>
    Wgsl = 2,

    /// <summary>
    /// All currently supported shading languages.
    /// </summary>
    All = Hlsl | Wgsl,
}
