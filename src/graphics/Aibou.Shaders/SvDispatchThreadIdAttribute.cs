namespace Aibou.Shaders;

/// <summary>
/// Marks a compute shader parameter as the global index of the current thread.
/// </summary>
/// <remarks>
/// Translated to the HLSL <c>SV_DispatchThreadID</c> semantic and the WGSL <c>@builtin(global_invocation_id)</c> attribute. The parameter must be of type <see cref="UInt3"/>.
/// </remarks>
[AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false, Inherited = false)]
public sealed class SvDispatchThreadIdAttribute : Attribute
{
}
