namespace Aibou.Animation.Vector;

/// <summary>Summary of rendered frames and their adjacent silhouette changes.</summary>
public sealed class VectorImageSequenceDiagnostics(
    IReadOnlyList<VectorImageFrameDelta> pairs,
    double meanTemporalJitter,
    float maximumTemporalJitter)
{
    /// <summary>Gets adjacent rendered-frame measurements.</summary>
    public IReadOnlyList<VectorImageFrameDelta> Pairs { get; } = pairs;
    /// <summary>Gets mean centroid second-difference magnitude in pixels.</summary>
    public double MeanTemporalJitter { get; } = meanTemporalJitter;
    /// <summary>Gets maximum centroid second-difference magnitude in pixels.</summary>
    public float MaximumTemporalJitter { get; } = maximumTemporalJitter;
}
