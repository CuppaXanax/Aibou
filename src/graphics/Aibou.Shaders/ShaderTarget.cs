namespace Aibou.Shaders;

/// <summary>
/// Provides compile-time constants that identify the shading language being generated.
/// </summary>
/// <remarks>
/// <para>
/// When an <see langword="if"/> statement inside an Aibou shader tests <see cref="IsHlsl"/> or <see cref="IsWgsl"/>, the generator
/// evaluates the condition at generation time and emits only the branch for the current language. Resources referenced only by
/// the discarded branch are not emitted, which allows a shader to use bindless resource arrays in HLSL and fixed bindings in WGSL.
/// </para>
/// <para>
/// When shader code runs on the CPU, both properties return <see langword="false"/>.
/// </para>
/// </remarks>
public static class ShaderTarget
{
    /// <summary>
    /// Gets a value indicating whether HLSL is being generated.
    /// </summary>
    /// <value><see langword="true"/> while generating HLSL; otherwise, <see langword="false"/>.</value>
    public static bool IsHlsl => false;

    /// <summary>
    /// Gets a value indicating whether WGSL is being generated.
    /// </summary>
    /// <value><see langword="true"/> while generating WGSL; otherwise, <see langword="false"/>.</value>
    public static bool IsWgsl => false;
}
