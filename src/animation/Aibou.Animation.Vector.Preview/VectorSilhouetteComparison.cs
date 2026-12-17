namespace Aibou.Animation.Vector;

/// <summary>Comparison of two alpha silhouettes.</summary>
public sealed class VectorSilhouetteComparison(
    VectorSilhouetteMetrics reference,
    VectorSilhouetteMetrics candidate,
    int intersectionPixels,
    int unionPixels,
    double intersectionOverUnion,
    int symmetricDifferencePixels)
{
    /// <summary>Gets reference silhouette measurements.</summary>
    public VectorSilhouetteMetrics Reference { get; } = reference;
    /// <summary>Gets candidate silhouette measurements.</summary>
    public VectorSilhouetteMetrics Candidate { get; } = candidate;
    /// <summary>Gets the intersecting foreground pixel count.</summary>
    public int IntersectionPixels { get; } = intersectionPixels;
    /// <summary>Gets the union foreground pixel count.</summary>
    public int UnionPixels { get; } = unionPixels;
    /// <summary>Gets intersection-over-union; two empty silhouettes compare as one.</summary>
    public double IntersectionOverUnion { get; } = intersectionOverUnion;
    /// <summary>Gets pixels present in exactly one silhouette.</summary>
    public int SymmetricDifferencePixels { get; } = symmetricDifferencePixels;
}
