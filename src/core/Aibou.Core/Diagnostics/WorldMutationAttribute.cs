namespace Aibou.Core.Diagnostics;

/// <summary>Marks a method that is an explicit world structural-mutation commit boundary.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class WorldMutationAttribute : Attribute
{
}
