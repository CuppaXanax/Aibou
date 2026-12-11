namespace Aibou.Shaders;

/// <summary>
/// Disables interpolation of a vertex shader output.
/// </summary>
/// <remarks>
/// Translated to the HLSL <c>nointerpolation</c> modifier and the WGSL <c>@interpolate(flat)</c> attribute. Integer outputs are never interpolated, so the generator applies the modifier to them automatically.
/// </remarks>
[AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
public sealed class NoInterpolationAttribute : Attribute
{
}
