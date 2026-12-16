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

    /// <summary>Gets or sets whether to generate binary asset and network codecs.</summary>
    public bool GenerateCodec { get; set; }

    /// <summary>Gets or sets whether to generate writable editor-inspection bindings.</summary>
    public bool GenerateEditorBindings { get; set; }

    /// <summary>Gets or sets whether to generate an allocation-free network delta serializer.</summary>
    public bool GenerateNetworkCodec { get; set; }
}
