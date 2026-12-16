namespace Aibou.ComponentModel;

/// <summary>Describes a component member without using reflection at runtime.</summary>
public readonly struct ComponentFieldMetadata
{
    /// <summary>Initializes field metadata.</summary>
    public ComponentFieldMetadata(string name, string typeName, int order, bool isTransient)
    {
        Name = name;
        TypeName = typeName;
        Order = order;
        IsTransient = isTransient;
    }

    /// <summary>Gets the tooling name.</summary>
    public string Name { get; }
    /// <summary>Gets the source type name.</summary>
    public string TypeName { get; }
    /// <summary>Gets the stable order.</summary>
    public int Order { get; }
    /// <summary>Gets whether the field is transient.</summary>
    public bool IsTransient { get; }
}
