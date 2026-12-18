namespace Aibou.Content.Cooking;

/// <summary>A resolved dependency supplied to a cooker that aggregates related assets.</summary>
public sealed class AssetCookAggregateInput
{
    /// <summary>Gets the dependency path as referenced by the aggregating asset.</summary>
    public string ReferencePath { get; }

    /// <summary>Gets the dependency's source-root-relative logical path.</summary>
    public string SourceRelativePath { get; }

    /// <summary>Gets the resolved dependency's stable asset type.</summary>
    public string AssetType { get; }

    /// <summary>Gets the dependency's authoring bytes.</summary>
    public ReadOnlyMemory<byte> SourceBytes { get; }

    /// <summary>Gets the dependency's cooked bytes.</summary>
    public ReadOnlyMemory<byte> CookedBytes { get; }

    /// <summary>Creates a resolved aggregate input.</summary>
    public AssetCookAggregateInput(
        string referencePath,
        string sourceRelativePath,
        string assetType,
        ReadOnlyMemory<byte> sourceBytes,
        ReadOnlyMemory<byte> cookedBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(referencePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRelativePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(assetType);
        ReferencePath = referencePath;
        SourceRelativePath = sourceRelativePath;
        AssetType = assetType;
        SourceBytes = sourceBytes;
        CookedBytes = cookedBytes;
    }
}
