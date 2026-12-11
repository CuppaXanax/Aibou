namespace Aibou.Shaders;

/// <summary>
/// Places a static field of a shader class in memory shared by all threads of a thread group.
/// </summary>
/// <remarks>
/// Translated to the HLSL <c>groupshared</c> storage class and the WGSL <c>var&lt;workgroup&gt;</c> address space. The field must
/// have a shader value type and no initializer.
/// </remarks>
[AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
public sealed class GroupSharedAttribute : Attribute
{
}
