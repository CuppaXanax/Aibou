namespace Aibou.Shaders;

/// <summary>
/// Marks a pixel shader parameter as the front-facing flag of the current primitive.
/// </summary>
/// <remarks>
/// Translated to the HLSL <c>SV_IsFrontFace</c> semantic and the WGSL <c>@builtin(front_facing)</c> attribute. The parameter must be of type <see cref="bool"/>.
/// </remarks>
[AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false, Inherited = false)]
public sealed class SvIsFrontFaceAttribute : Attribute
{
}
