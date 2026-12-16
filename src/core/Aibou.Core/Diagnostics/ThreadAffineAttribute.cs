namespace Aibou.Core.Diagnostics;

/// <summary>Marks a type or member that may only be accessed from thread-affine code.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Field, Inherited = false)]
public sealed class ThreadAffineAttribute : Attribute
{
}
