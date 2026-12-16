namespace Aibou.Core.Diagnostics;

/// <summary>Marks a parameter whose value is borrowed and must not escape or change ownership.</summary>
[AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
public sealed class BorrowedAttribute : Attribute
{
}
