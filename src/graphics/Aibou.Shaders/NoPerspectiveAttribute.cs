namespace Aibou.Shaders;

/// <summary>
/// Requests screen-space linear (affine, non-perspective-corrected) interpolation of a vertex shader output.
/// </summary>
/// <remarks>
/// Translated to the HLSL <c>noperspective</c> modifier and the WGSL <c>@interpolate(linear)</c> attribute.
/// </remarks>
[AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
public sealed class NoPerspectiveAttribute : Attribute
{
}
