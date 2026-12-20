namespace Aibou.Content.Importers;

/// <summary>Skin influence import quality settings.</summary>
public sealed class GltfSkinningOptions
{
    /// <summary>Maximum influences retained per vertex. Use <see cref="int.MaxValue"/> to retain all positive weights.</summary>
    public int MaximumInfluences { get; init; } = 8;
    /// <summary>Policy applied when an input vertex exceeds <see cref="MaximumInfluences"/>.</summary>
    public SkinInfluenceReductionPolicy ReductionPolicy { get; init; } = SkinInfluenceReductionPolicy.KeepLargestWeights;

    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(MaximumInfluences, 4);
    }
}
