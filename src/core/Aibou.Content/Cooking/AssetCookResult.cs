namespace Aibou.Content.Cooking;

/// <summary>
/// Describes the outcome of cooking a single authoring asset through an <see cref="IAssetCooker"/>.
/// </summary>
public readonly record struct AssetCookResult(
    string SourceRelativePath,
    string OutputRelativePath,
    long SourceBytes,
    long CookedBytes,
    bool UpToDate,
    string CookerName);
