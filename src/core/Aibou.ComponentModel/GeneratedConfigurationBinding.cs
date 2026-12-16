namespace Aibou.ComponentModel;

/// <summary>Applies a configuration string to a target through a generated parser and setter.</summary>
public sealed class GeneratedConfigurationBinding
{
    /// <summary>Initializes a generated configuration binding.</summary>
    public GeneratedConfigurationBinding(string key, string declaringTypeName, string memberName, GeneratedConfigurationApplier apply)
    {
        Key = key ?? throw new ArgumentNullException(nameof(key));
        DeclaringTypeName = declaringTypeName ?? throw new ArgumentNullException(nameof(declaringTypeName));
        MemberName = memberName ?? throw new ArgumentNullException(nameof(memberName));
        Apply = apply ?? throw new ArgumentNullException(nameof(apply));
    }

    /// <summary>Gets the configuration key.</summary>
    public string Key { get; }
    /// <summary>Gets the declaring type name.</summary>
    public string DeclaringTypeName { get; }
    /// <summary>Gets the bound member name.</summary>
    public string MemberName { get; }
    /// <summary>Parses and applies the supplied value.</summary>
    public GeneratedConfigurationApplier Apply { get; }
}
