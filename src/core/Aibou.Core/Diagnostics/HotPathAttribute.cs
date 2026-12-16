namespace Aibou.Core.Diagnostics;

/// <summary>Marks a method as latency-sensitive.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class HotPathAttribute : Attribute
{
}
