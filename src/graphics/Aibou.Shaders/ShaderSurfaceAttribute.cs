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

    /// <summary>Declares a surface that inherits the selected standard rendering pass family.</summary>
    /// <param name="name">The source-level surface name used by generated typed accessors.</param>
    /// <param name="family">The standard rendering pass family to inherit.</param>
    public ShaderSurfaceAttribute(string name, ShaderSurfaceFamily family)
    {
        Name = name;
        Family = family;
        ProgramNames = [];
    }

    /// <summary>Gets the source-level surface name.</summary>
    public string Name { get; }

    /// <summary>Gets the names of the programs included in the surface.</summary>
    public string[] ProgramNames { get; }

    /// <summary>Gets the inherited standard pass family, or <see cref="ShaderSurfaceFamily.None"/> for a standalone surface.</summary>
    public ShaderSurfaceFamily Family { get; }

    /// <summary>Gets or sets the explicit stable GUID; omitted IDs are derived from logical names.</summary>
    public string? AssetId { get; set; }

    /// <summary>Gets or sets the version of the declared surface parameter layout.</summary>
    public int LayoutVersion { get; set; } = 1;
}
