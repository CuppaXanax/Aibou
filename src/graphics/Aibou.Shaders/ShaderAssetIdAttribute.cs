namespace Aibou.Shaders;

/// <summary>Assigns an explicit stable identity to a shader contract asset.</summary>
[AttributeUsage(
    AttributeTargets.Class | AttributeTargets.Method | AttributeTargets.Field | AttributeTargets.Property,
    AllowMultiple = false,
    Inherited = false)]
public sealed class ShaderAssetIdAttribute : Attribute
{
    /// <summary>Initializes an explicit shader asset identity.</summary>
    /// <param name="assetId">A canonical lowercase GUID in D format.</param>
    public ShaderAssetIdAttribute(string assetId) => AssetId = assetId;

    /// <summary>Gets the stable asset identity.</summary>
    public string AssetId { get; }
}
