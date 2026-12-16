namespace Aibou.Core.Diagnostics;

/// <summary>Marks a method running on the frame thread where blocking operations are forbidden.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class FrameThreadOnlyAttribute : Attribute
{
}
