namespace Aibou.Shaders;

/// <summary>
/// Includes a shader declaration only when a preprocessor symbol is defined at shader compile time.
/// </summary>
/// <remarks>
/// <para>
/// In HLSL the declaration is wrapped in <c>#ifdef Symbol</c> / <c>#endif</c>, so the defines passed to the shader compiler select the variant.
/// WGSL has no preprocessor; declarations marked with this attribute are omitted from WGSL output, which matches
/// <see cref="ShaderDefines.IsDefined(string)"/> evaluating to <see langword="false"/> for WGSL. Shader templates
/// (<see cref="AibouShaderAttribute.Template"/>) and <see cref="ShaderModuleAttribute"/> source modules are completed by the Aibou
/// shader preprocessor, so they wrap the declaration in <c>#ifdef</c> / <c>#endif</c> in WGSL too.
/// </para>
/// <para>
/// The attribute cannot be applied to a field of a constant buffer structure because that would make the buffer layout depend
/// on the defines; the generator reports <c>AIBOU020</c> in that case.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Method | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
public sealed class IfDefinedAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="IfDefinedAttribute"/> class.
    /// </summary>
    /// <param name="symbol">The preprocessor symbol that must be defined.</param>
    public IfDefinedAttribute(string symbol)
    {
        Symbol = symbol;
    }

    /// <summary>
    /// Gets the preprocessor symbol that must be defined.
    /// </summary>
    /// <value>The symbol name.</value>
    public string Symbol { get; }
}
