namespace Aibou.Core.Diagnostics;

/// <summary>Marks a method whose normal execution must not allocate managed memory.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class AllocationFreeAttribute : Attribute
{
}
