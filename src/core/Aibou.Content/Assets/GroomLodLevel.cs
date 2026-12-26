namespace Aibou.Content.Assets;

/// <summary>Describes one level of detail for an <see cref="AibouGroom"/> with area-preserving width compensation.</summary>
public readonly record struct GroomLodLevel(
    int LodIndex,
    float MaxScreenSpaceError,
    float StrandKeepRatio,
    float WidthScale,
    int MaxSegmentsPerStrand,
    bool UseCards);
