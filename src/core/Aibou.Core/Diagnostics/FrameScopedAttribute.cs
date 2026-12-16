namespace Aibou.Core.Diagnostics;

/// <summary>Marks a value whose validity is limited to the current frame and must not escape it.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Parameter | AttributeTargets.ReturnValue, Inherited = false)]
public sealed class FrameScopedAttribute : Attribute
{
}
