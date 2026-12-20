namespace Aibou.Content.Importers;

/// <summary>Skin influence import quality settings.</summary>
public sealed class GltfSkinningOptions
{
    /// <summary>Maximum influences retained per vertex. Only 4 and 8 are supported.</summary>
    public int MaximumInfluences { get; init; } = 8;
    /// <summary>Policy applied when an input vertex exceeds <see cref="MaximumInfluences"/>.</summary>
    public SkinInfluenceReductionPolicy ReductionPolicy { get; init; } = SkinInfluenceReductionPolicy.KeepLargestWeights;

    internal void Validate()
    {
        if (MaximumInfluences is not (4 or 8))
        {
            throw new ArgumentOutOfRangeException(nameof(MaximumInfluences), "Maximum influences must be 4 or 8.");
        }
    }
}

