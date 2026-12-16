namespace Aibou.Animation.Vector;

/// <summary>A sampled normalized path-trim range.</summary>
public readonly struct VectorPathTrimParameters(float start, float end, float offset)
{
    /// <summary>Normalized trim start.</summary>
    public float Start { get; } = start;
    /// <summary>Normalized trim end.</summary>
    public float End { get; } = end;
    /// <summary>Normalized trim offset.</summary>
    public float Offset { get; } = offset;
}
