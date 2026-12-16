namespace Aibou.Core.Diagnostics;

/// <summary>Marks a method whose return value is part of its required contract.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class MustUseReturnValueAttribute : Attribute
{
}
