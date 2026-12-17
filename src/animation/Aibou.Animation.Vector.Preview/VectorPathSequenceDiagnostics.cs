namespace Aibou.Animation.Vector;

/// <summary>Temporal path sequence summary and adjacent-frame diagnostics.</summary>
public sealed class VectorPathSequenceDiagnostics(
    IReadOnlyList<VectorContourContinuity> pairs,
    double meanTemporalJitter,
    float maximumTemporalJitter)
{
    /// <summary>Gets adjacent frame-pair diagnostics.</summary>
    public IReadOnlyList<VectorContourContinuity> Pairs { get; } = pairs;
    /// <summary>Gets mean second-difference magnitude over comparable triples.</summary>
    public double MeanTemporalJitter { get; } = meanTemporalJitter;
    /// <summary>Gets the maximum second-difference magnitude over comparable triples.</summary>
    public float MaximumTemporalJitter { get; } = maximumTemporalJitter;
    /// <summary>Gets the number of adjacent pairs with changed path topology.</summary>
    public int TopologyChangeCount => Pairs.Count(pair => pair.TopologyChanged);
}
