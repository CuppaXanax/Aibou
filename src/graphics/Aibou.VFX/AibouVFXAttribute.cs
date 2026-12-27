namespace Aibou.VFX;

/// <summary>Generates a compute kernel from a static partial class's VFXPoint Update(VFXPoint, VFXFrame, uint).</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class AibouVFXAttribute(string name) : Attribute
{
    /// <summary>Stable shader module name.</summary>
    public string Name { get; } = name;
}
