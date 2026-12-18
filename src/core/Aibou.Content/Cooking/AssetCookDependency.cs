namespace Aibou.Content.Cooking;

/// <summary>Describes a source reference and the asset kind it requires.</summary>
public readonly record struct AssetCookDependency(
    string Path,
    string ExpectedAssetType,
    int Line = 0,
    int Column = 0);
