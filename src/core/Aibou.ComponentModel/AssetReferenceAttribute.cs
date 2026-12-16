namespace Aibou.ComponentModel;

/// <summary>Declares a build-time asset path that the asset cooker can validate and process.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class AssetReferenceAttribute : Attribute
{
    /// <summary>Initializes a build-time asset reference.</summary>
    public AssetReferenceAttribute(string path) => Path = path;

    /// <summary>Gets the source-root-relative asset path.</summary>
    public string Path { get; }
}
