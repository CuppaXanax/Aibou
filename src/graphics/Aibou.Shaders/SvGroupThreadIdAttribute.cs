namespace Aibou.Shaders;

/// <summary>
/// Marks a compute shader parameter as the index of the current thread within its thread group.
/// </summary>
/// <remarks>
/// Translated to the HLSL <c>SV_GroupThreadID</c> semantic and the WGSL <c>@builtin(local_invocation_id)</c> attribute. The parameter must be of type <see cref="UInt3"/>.
/// </remarks>
[AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false, Inherited = false)]
public sealed class SvGroupThreadIdAttribute : Attribute
{
}
