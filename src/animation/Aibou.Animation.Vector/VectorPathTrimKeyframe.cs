namespace Aibou.Animation.Vector;

/// <summary>One keyframe for normalized path-trim start, end, and offset values.</summary>
public readonly struct VectorPathTrimKeyframe(float time, float start, float end, float offset = 0)
{
    /// <summary>Key time in seconds.</summary>
    public float Time { get; } = time;
    /// <summary>Normalized trim start.</summary>
    public float Start { get; } = start;
    /// <summary>Normalized trim end.</summary>
    public float End { get; } = end;
    /// <summary>Normalized trim offset; may be negative or greater than one.</summary>
    public float Offset { get; } = offset;
}
