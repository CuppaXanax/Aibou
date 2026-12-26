namespace Aibou.Shaders;

/// <summary>
/// Declares the members of a constant buffer as writable per-invocation globals when a preprocessor symbol is defined.
/// </summary>
/// <remarks>
/// Shading modules normally read per-draw constants from a bound constant buffer. A shader that evaluates many different
/// materials in one invocation, such as a ray-hit shader, defines <see cref="Symbol"/> with
/// <see cref="ShaderDefineAttribute"/> and assigns the members before calling the same modules. WGSL output always
/// declares the constant buffer.
/// </remarks>
[AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
public sealed class PrivateWhenDefinedAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PrivateWhenDefinedAttribute"/> class.
    /// </summary>
    /// <param name="symbol">The preprocessor symbol that selects private storage.</param>
    public PrivateWhenDefinedAttribute(string symbol) => Symbol = symbol;

    /// <summary>
    /// Gets the preprocessor symbol that selects private storage.
    /// </summary>
    /// <value>The symbol name.</value>
    public string Symbol { get; }
}
