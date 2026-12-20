namespace Aibou.Content.Importers;

/// <summary>Controls how imported glTF influences exceeding the supported maximum are handled.</summary>
public enum SkinInfluenceReductionPolicy
{
    /// <summary>Keep the largest weights, discard the remainder, and renormalize the kept weights.</summary>
    KeepLargestWeights,
    /// <summary>Reject a mesh if any vertex exceeds the configured maximum.</summary>
    Reject
}
