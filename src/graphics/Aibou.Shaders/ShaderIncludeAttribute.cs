namespace Aibou.Shaders;

/// <summary>
/// Adds a preprocessor <c>#include</c> directive to the HLSL and WGSL source generated for a shader template.
/// </summary>
/// <remarks>
/// <para>
/// Only shader classes whose <see cref="AibouShaderAttribute.Template"/> property is <see langword="true"/> may use this attribute,
/// because only templates are passed through the Aibou shader preprocessor before compilation. The directives are written after
/// the includes of the <see cref="ShaderModuleAttribute"/> source modules that the template references, in declaration order.
/// </para>
/// <para>
/// Use it to splice code that is supplied at run time, such as the material surface function bound to the
/// <c>&lt;AibouSurface&gt;</c> virtual include, and declare the functions that the included code defines with
/// <see cref="ShaderExternAttribute"/>.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// [AibouShader("ForwardMain", LogicalPath = "Passes/ForwardMain", Template = true)]
/// [ShaderInclude("AibouSurface", IsSystem = true)]
/// internal static partial class ForwardMainShader
/// {
/// }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class ShaderIncludeAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ShaderIncludeAttribute"/> class.
    /// </summary>
    /// <param name="path">The include path or virtual include name.</param>
    public ShaderIncludeAttribute(string path)
    {
        Path = path;
    }

    /// <summary>
    /// Gets the include path or virtual include name.
    /// </summary>
    /// <value>The path written to the <c>#include</c> directive.</value>
    public string Path { get; }

    /// <summary>
    /// Gets or sets a value indicating whether the directive uses angle brackets.
    /// </summary>
    /// <value><see langword="true"/> to emit <c>#include &lt;Path&gt;</c>; <see langword="false"/> to emit <c>#include "Path"</c>. The default is <see langword="false"/>.</value>
    public bool IsSystem { get; set; }
}
