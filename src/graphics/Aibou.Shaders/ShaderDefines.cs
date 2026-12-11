namespace Aibou.Shaders;

/// <summary>
/// Provides access to preprocessor symbols supplied when a generated HLSL shader is compiled.
/// </summary>
/// <remarks>
/// <see cref="IsDefined(string)"/> may only be used as the complete condition of an <see langword="if"/> statement, optionally
/// negated with <c>!</c>. In HLSL the statement becomes an <c>#ifdef</c> / <c>#else</c> / <c>#endif</c> block. WGSL has no
/// preprocessor, so the condition evaluates to <see langword="false"/> when WGSL is generated, except in shader templates
/// (<see cref="AibouShaderAttribute.Template"/>) and <see cref="ShaderModuleAttribute"/> source modules, which the Aibou shader
/// preprocessor completes at run time and which therefore use <c>#ifdef</c> blocks in WGSL as well.
/// </remarks>
public static class ShaderDefines
{
    /// <summary>
    /// Determines whether a preprocessor symbol is defined.
    /// </summary>
    /// <param name="symbol">The symbol to test. Must be a string literal or constant.</param>
    /// <returns><see langword="true"/> if <paramref name="symbol"/> is defined; otherwise, <see langword="false"/>. Always <see langword="false"/> on the CPU.</returns>
    public static bool IsDefined(string symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        return false;
    }
}
