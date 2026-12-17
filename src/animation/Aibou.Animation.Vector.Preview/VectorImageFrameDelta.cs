namespace Aibou.Animation.Vector;

/// <summary>Adjacent-frame rendered silhouette and pixel-change diagnostics.</summary>
public sealed class VectorImageFrameDelta(
    int fromFrame,
    int toFrame,
    double intersectionOverUnion,
    float centroidDisplacement,
    float changedPixelRatio,
    float temporalJitter)
{
    /// <summary>Gets the earlier frame.</summary>
    public int FromFrame { get; } = fromFrame;
    /// <summary>Gets the later frame.</summary>
    public int ToFrame { get; } = toFrame;
    /// <summary>Gets silhouette intersection-over-union.</summary>
    public double IntersectionOverUnion { get; } = intersectionOverUnion;
    /// <summary>Gets centroid displacement in pixels.</summary>
    public float CentroidDisplacement { get; } = centroidDisplacement;
    /// <summary>Gets the fraction of pixels changed from the earlier frame.</summary>
    public float ChangedPixelRatio { get; } = changedPixelRatio;
    /// <summary>Gets centroid second-difference jitter, or zero without a prior frame.</summary>
    public float TemporalJitter { get; } = temporalJitter;
}
