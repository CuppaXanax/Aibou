namespace Aibou.Animation.Vector;

/// <summary>One keyframe for stroke dash phase.</summary>
public readonly struct VectorDashOffsetKeyframe(float time, float offset)
{
    /// <summary>Key time in seconds.</summary>
    public float Time { get; } = time;
    /// <summary>Dash phase in drawing units.</summary>
    public float Offset { get; } = offset;
}
