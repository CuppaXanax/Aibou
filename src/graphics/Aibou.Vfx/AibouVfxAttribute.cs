namespace Aibou.Vfx;

/// <summary>Generates a compute kernel from a static partial class's VfxPoint Update(VfxPoint, VfxFrame, uint).</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class AibouVfxAttribute(string name) : Attribute
{
    /// <summary>Stable shader module name.</summary>
    public string Name { get; } = name;
}
