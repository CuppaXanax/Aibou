namespace Aibou.ComponentModel;

/// <summary>Describes a component discovered by the component metadata generator.</summary>
public sealed class ComponentMetadata
{
    /// <summary>Initializes metadata.</summary>
    public ComponentMetadata(string typeName, string name, int version, ReadOnlyMemory<ComponentFieldMetadata> fields)
    {
        TypeName = typeName;
        Name = name;
        Version = version;
        Fields = fields;
    }

    /// <summary>Gets the fully qualified source type name.</summary>
    public string TypeName { get; }
    /// <summary>Gets the stable tooling name.</summary>
    public string Name { get; }
    /// <summary>Gets the schema version.</summary>
    public int Version { get; }
    /// <summary>Gets the fields in stable generated order.</summary>
    public ReadOnlyMemory<ComponentFieldMetadata> Fields { get; }
}
