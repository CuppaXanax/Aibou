namespace Aibou.ComponentModel;

/// <summary>Maps a public component member to a stable material parameter name.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class MaterialBindingAttribute : Attribute
{
    /// <summary>Initializes a material parameter binding.</summary>
    public MaterialBindingAttribute(string name) => Name = name;

    /// <summary>Gets the stable material parameter name.</summary>
    public string Name { get; }
}
