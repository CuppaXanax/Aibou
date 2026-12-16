namespace Aibou.Core.Diagnostics;

/// <summary>Marks a resource type, method, or return value that must be disposed or transferred.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Method | AttributeTargets.ReturnValue, Inherited = false)]
public sealed class MustDisposeAttribute : Attribute
{
}
