namespace Aibou.Shaders;

/// <summary>
/// Marks a static field of a structure type as a constant buffer (HLSL <c>cbuffer</c>, WGSL <c>var&lt;uniform&gt;</c>).
/// </summary>
/// <remarks>
/// <para>
/// In HLSL the structure fields are flattened into a <c>cbuffer</c> block named after the structure, so <c>Constants.Exposure</c>
/// is emitted as <c>Exposure</c>. In WGSL the structure is emitted as-is and bound as a uniform variable.
/// </para>
/// <para>
/// The generator verifies that the C# sequential layout of the structure matches HLSL constant buffer packing and WGSL uniform
/// layout rules, and reports <c>AIBOU021</c> when they differ. Fields of a constant buffer structure cannot be conditionally
/// compiled with <see cref="IfDefinedAttribute"/> (<c>AIBOU020</c>).
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
public sealed class ConstantBufferAttribute : Attribute
{
}
