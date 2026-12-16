namespace Aibou.Core.Diagnostics;

/// <summary>Marks a method whose result must not depend on process-local nondeterminism.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class DeterministicAttribute : Attribute
{
}
