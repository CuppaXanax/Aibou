namespace Aibou.ComponentModel;

/// <summary>Overrides metadata for a component field or property.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class ComponentFieldAttribute : Attribute
{
    /// <summary>Gets or sets the stable field order. Unordered members follow in name order.</summary>
    public int Order { get; set; } = -1;

    /// <summary>Gets or sets the tooling name.</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets whether the member is excluded from runtime tooling.</summary>
    public bool Transient { get; set; }
}
