namespace Aibou.Animation.Vector;

/// <summary>A named exposure track plus an independent optional motion track.</summary>
public sealed class VectorLayer
{
    /// <summary>Stable layer ID within its symbol.</summary>
    public required string Id { get; init; }
    /// <summary>Stable exposure track ID within this layer.</summary>
    public string CelTrack { get; init; } = "art";
    /// <summary>Stable motion track ID within this layer.</summary>
    public string MotionTrack { get; init; } = "motion";
    /// <summary>Sample on ones, twos or threes, anchored at the latest key.</summary>
    public int Step { get; init; } = 1;
    /// <summary>Held drawing changes, blanks and replacements in increasing frame order.</summary>
    public List<VectorCel> Cels { get; init; } = [];
    /// <summary>Transform keys in increasing frame order.</summary>
    public List<VectorPose> Poses { get; init; } = [];
}
