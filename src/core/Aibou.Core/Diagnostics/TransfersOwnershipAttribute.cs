namespace Aibou.Core.Diagnostics;

/// <summary>Marks a parameter for which the callee accepts and assumes ownership.</summary>
[AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
public sealed class TransfersOwnershipAttribute : Attribute
{
}
