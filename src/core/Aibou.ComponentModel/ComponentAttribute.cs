namespace Aibou.ComponentModel;

/// <summary>Opts a component into AOT-friendly compile-time metadata generation.</summary>
[AttributeUsage(AttributeTargets.Struct | AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class ComponentAttribute : Attribute
{
    /// <summary>Initializes a component declaration.</summary>
    public ComponentAttribute() { }

    /// <summary>Gets or sets the stable tooling name.</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets the schema version.</summary>
    public int Version { get; set; } = 1;
}
