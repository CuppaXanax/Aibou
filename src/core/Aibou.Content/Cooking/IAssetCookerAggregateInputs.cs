namespace Aibou.Content.Cooking;

/// <summary>Provides resolved dependency assets to a cooker that aggregates assets of declared types.</summary>
public interface IAssetCookerAggregateInputs
{
    /// <summary>Gets the asset types whose resolved dependencies are supplied as aggregate inputs.</summary>
    IReadOnlyCollection<string> AggregateAssetTypes { get; }
}
