namespace Aibou.ComponentModel;

/// <summary>Describes a generated source-root-relative asset reference.</summary>
public sealed class GeneratedAssetReference
{
    /// <summary>Initializes a generated asset reference.</summary>
    public GeneratedAssetReference(string path, string declaringTypeName, string memberName)
    {
        Path = path ?? throw new ArgumentNullException(nameof(path));
        DeclaringTypeName = declaringTypeName ?? throw new ArgumentNullException(nameof(declaringTypeName));
        MemberName = memberName ?? throw new ArgumentNullException(nameof(memberName));
    }

    /// <summary>Gets the source-root-relative asset path.</summary>
    public string Path { get; }
    /// <summary>Gets the declaring type name.</summary>
    public string DeclaringTypeName { get; }
    /// <summary>Gets the field or property name.</summary>
    public string MemberName { get; }
}
