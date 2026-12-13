namespace Aibou.Shaders;

/// <summary>
/// Specifies the shading languages that the Aibou shader generator emits for a shader.
/// </summary>
/// <remarks>
/// This enumeration supports a bitwise combination of its member values. Use <see cref="All"/> for shaders that run on every
/// backend, <see cref="Hlsl"/> for shaders that require features unavailable in WGSL (such as 64-bit atomics or bindless
/// resource arrays), and <see cref="Wgsl"/> for shaders that only run in the browser.
/// Each flag corresponds to the bit position of its <see cref="ShaderLanguage"/> value.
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
