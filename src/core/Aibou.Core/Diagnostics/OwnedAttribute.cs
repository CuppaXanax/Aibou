namespace Aibou.Core.Diagnostics;

/// <summary>Marks a parameter or return value whose resource ownership belongs to the receiving side.</summary>
[AttributeUsage(AttributeTargets.Parameter | AttributeTargets.ReturnValue, Inherited = false)]
public sealed class OwnedAttribute : Attribute
{
}
