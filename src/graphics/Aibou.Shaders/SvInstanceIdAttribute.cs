namespace Aibou.Shaders;

/// <summary>
/// Marks a vertex shader parameter as the index of the current instance.
/// </summary>
/// <remarks>
/// Translated to the HLSL <c>SV_InstanceID</c> semantic and the WGSL <c>@builtin(instance_index)</c> attribute. The parameter must be of type <see cref="uint"/>.
/// </remarks>
[AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false, Inherited = false)]
public sealed class SvInstanceIdAttribute : Attribute
{
}
