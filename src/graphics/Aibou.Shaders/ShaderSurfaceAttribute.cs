namespace Aibou.Shaders;

/// <summary>Declares a named shader surface and the programs that implement it.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class ShaderSurfaceAttribute : Attribute
{
    /// <summary>Declares a surface backed by the named shader programs.</summary>
    /// <param name="name">The source-level surface name used by generated typed accessors.</param>
    /// <param name="programNames">Program names included in the surface.</param>
    public ShaderSurfaceAttribute(string name, params string[] programNames)
    {
        Name = name;
        ProgramNames = programNames;
    }

    /// <summary>Gets the source-level surface name.</summary>
    public string Name { get; }

    /// <summary>Gets the names of the programs included in the surface.</summary>
    public string[] ProgramNames { get; }

    /// <summary>Gets or sets the explicit stable GUID; omitted IDs are derived from logical names.</summary>
    public string? AssetId { get; set; }
}
