namespace Aibou.Shaders;

/// <summary>
/// Marks a static class whose structures, constants, resources, and helper methods can be shared by several Aibou shaders.
/// </summary>
/// <remarks>
/// A shader module produces no output of its own. When a class marked with <see cref="AibouShaderAttribute"/> references a member
/// of a shader module, the generator translates that member into the referencing shader's HLSL and WGSL source.
/// </remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class ShaderModuleAttribute : Attribute
{
}
