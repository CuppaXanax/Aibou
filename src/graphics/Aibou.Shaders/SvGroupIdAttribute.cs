namespace Aibou.Shaders;

/// <summary>
/// Marks a compute shader parameter as the index of the current thread group.
/// </summary>
/// <remarks>
/// Translated to the HLSL <c>SV_GroupID</c> semantic and the WGSL <c>@builtin(workgroup_id)</c> attribute. The parameter must be of type <see cref="UInt3"/>.
/// </remarks>
[AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false, Inherited = false)]
public sealed class SvGroupIdAttribute : Attribute
{
}
