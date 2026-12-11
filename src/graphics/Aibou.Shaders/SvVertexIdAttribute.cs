namespace Aibou.Shaders;

/// <summary>
/// Marks a vertex shader parameter as the index of the current vertex.
/// </summary>
/// <remarks>
/// Translated to the HLSL <c>SV_VertexID</c> semantic and the WGSL <c>@builtin(vertex_index)</c> attribute. The parameter must be of type <see cref="uint"/>.
/// </remarks>
[AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false, Inherited = false)]
public sealed class SvVertexIdAttribute : Attribute
{
}
