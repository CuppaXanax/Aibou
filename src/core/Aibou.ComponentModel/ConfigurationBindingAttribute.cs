namespace Aibou.ComponentModel;

/// <summary>Binds a public component member to a configuration key.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class ConfigurationBindingAttribute : Attribute
{
    /// <summary>Initializes a configuration binding.</summary>
    public ConfigurationBindingAttribute(string key) => Key = key;

    /// <summary>Gets the configuration key.</summary>
    public string Key { get; }
}
