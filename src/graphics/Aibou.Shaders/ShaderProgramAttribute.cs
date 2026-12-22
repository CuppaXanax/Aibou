using Aibou.Shaders.Contracts;

namespace Aibou.Shaders;

/// <summary>Declares a named, explicit shader program composition.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class ShaderProgramAttribute : Attribute
{
    /// <summary>Declares a program composed from the named shader entries.</summary>
    /// <param name="name">The source-level name used by generated typed accessors.</param>
    /// <param name="kind">The program pipeline kind.</param>
    /// <param name="entryNames">Entry method names in execution-stage order.</param>
    public ShaderProgramAttribute(string name, ShaderProgramKind kind, params string[] entryNames)
    {
        Name = name;
        Kind = kind;
        EntryNames = entryNames;
    }

    /// <summary>Gets the source-level program name.</summary>
    public string Name { get; }

    /// <summary>Gets the pipeline kind of the program.</summary>
    public ShaderProgramKind Kind { get; }

    /// <summary>Gets the ordered source entry method names in this program.</summary>
    public string[] EntryNames { get; }

    /// <summary>Gets or sets the explicit stable GUID; omitted IDs are derived from logical names.</summary>
    public string? AssetId { get; set; }
}
