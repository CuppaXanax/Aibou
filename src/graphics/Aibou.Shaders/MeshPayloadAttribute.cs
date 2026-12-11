namespace Aibou.Shaders;

/// <summary>
/// Marks the parameter of a mesh shader entry point that receives the payload written by the amplification shader.
/// </summary>
/// <remarks>
/// Translated to the HLSL <c>in payload</c> parameter modifier. Mesh shaders are HLSL-only.
/// </remarks>
[AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false, Inherited = false)]
public sealed class MeshPayloadAttribute : Attribute
{
}
