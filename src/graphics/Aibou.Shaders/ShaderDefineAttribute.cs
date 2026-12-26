namespace Aibou.Shaders;

/// <summary>
/// Defines a preprocessor symbol at the start of the HLSL generated for a shader class.
/// </summary>
/// <remarks>
/// Use this for a symbol the shader always requires from the modules it references. Symbols that select a permutation
/// belong in the compile request instead. WGSL output has no preprocessor and ignores this attribute.
/// </remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class ShaderDefineAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ShaderDefineAttribute"/> class.
    /// </summary>
    /// <param name="symbol">The preprocessor symbol to define.</param>
    public ShaderDefineAttribute(string symbol) => Symbol = symbol;

    /// <summary>
    /// Gets the preprocessor symbol to define.
    /// </summary>
    /// <value>The symbol name.</value>
    public string Symbol { get; }
}
