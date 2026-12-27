namespace Aibou.VFX;

/// <summary>Generates a 2D/3D compute grid kernel from a static partial class's Float4 Update(Int3, VFXGridFrame).</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class AibouGridAttribute(string name) : Attribute
{
    /// <summary>Stable shader module name.</summary>
    public string Name { get; } = name;
}
