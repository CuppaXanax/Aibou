namespace Aibou.Shaders;

/// <summary>
/// Specifies the HLSL input-layout semantic and WGSL location of a vertex attribute.
/// </summary>
/// <remarks>
/// Apply this attribute to every field of a structure used as a vertex shader input. Unless <see cref="Location"/> is set, the WGSL
/// location is the zero-based ordinal of the field among the vertex attributes of the structure.
/// </remarks>
[AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
public sealed class VertexInputAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="VertexInputAttribute"/> class.
    /// </summary>
    /// <param name="semantic">The HLSL semantic name, such as <c>POSITION</c> or <c>TEXCOORD</c>.</param>
    /// <param name="semanticIndex">The HLSL semantic index. The default is 0.</param>
    public VertexInputAttribute(string semantic, int semanticIndex = 0)
    {
        Semantic = semantic;
        SemanticIndex = semanticIndex;
    }

    /// <summary>
    /// Gets the HLSL semantic name.
    /// </summary>
    /// <value>The semantic name without the index.</value>
    public string Semantic { get; }

    /// <summary>
    /// Gets the HLSL semantic index.
    /// </summary>
    /// <value>The semantic index appended to <see cref="Semantic"/>.</value>
    public int SemanticIndex { get; }

    /// <summary>
    /// Gets or sets the explicit WGSL location of the attribute.
    /// </summary>
    /// <value>The <c>@location</c> index, or -1 to use the field ordinal. The default is -1.</value>
    public int Location { get; set; } = -1;
}
