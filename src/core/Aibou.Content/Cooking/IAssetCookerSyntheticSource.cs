namespace Aibou.Content.Cooking;

/// <summary>Declares source bytes that are cooked when no explicit asset is discovered for this cooker.</summary>
public interface IAssetCookerSyntheticSource : IAssetCooker
{
    /// <summary>Gets the stable, source-root-relative path used for the synthetic input.</summary>
    string SyntheticSourcePath { get; }

    /// <summary>Gets the deterministic authoring bytes for the synthetic input.</summary>
    ReadOnlyMemory<byte> SyntheticSourceBytes { get; }
}
