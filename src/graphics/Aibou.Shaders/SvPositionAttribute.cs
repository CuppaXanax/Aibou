namespace Aibou.Shaders;

/// <summary>
/// Marks a field of a vertex shader output or pixel shader input structure as the clip-space position.
/// </summary>
/// <remarks>
/// Translated to the HLSL <c>SV_POSITION</c> semantic and the WGSL <c>@builtin(position)</c> attribute. The field must be of type <see cref="Float4"/>.
/// </remarks>
[AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
public sealed class SvPositionAttribute : Attribute
{
}
