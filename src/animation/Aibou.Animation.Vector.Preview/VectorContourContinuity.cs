namespace Aibou.Animation.Vector;

/// <summary>Pairwise contour and motion diagnostics for adjacent path frames.</summary>
public sealed class VectorContourContinuity(
    int fromFrame,
    int toFrame,
    bool contourCountChanged,
    bool topologyChanged,
    float meanContourDisplacement,
    float maximumContourDisplacement)
{
    /// <summary>Gets the earlier frame.</summary>
    public int FromFrame { get; } = fromFrame;
    /// <summary>Gets the later frame.</summary>
    public int ToFrame { get; } = toFrame;
    /// <summary>Gets whether the number of flattened contours changed.</summary>
    public bool ContourCountChanged { get; } = contourCountChanged;
    /// <summary>Gets whether encoded verbs or contour closure changed.</summary>
    public bool TopologyChanged { get; } = topologyChanged;
    /// <summary>Gets mean arc-length-sampled displacement in path units.</summary>
    public float MeanContourDisplacement { get; } = meanContourDisplacement;
    /// <summary>Gets maximum arc-length-sampled displacement in path units.</summary>
    public float MaximumContourDisplacement { get; } = maximumContourDisplacement;
    /// <summary>Gets mean second-difference motion magnitude for this pair, or zero without a prior sample.</summary>
    public float TemporalJitter { get; internal set; }
}
