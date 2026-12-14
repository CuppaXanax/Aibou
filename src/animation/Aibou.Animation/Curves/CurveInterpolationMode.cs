namespace Aibou.Animation.Curves;

/// <summary>
/// Specifies how a curve interpolates between consecutive keyframes.
/// </summary>
public enum CurveInterpolationMode
{
    /// <summary>Holds the starting keyframe value constant until the next keyframe time is reached.</summary>
    Step = 0,

    /// <summary>Linearly interpolates between consecutive keyframes (shortest-path slerp for quaternions).</summary>
    Linear = 1,

    /// <summary>Interpolates smoothly using cubic Hermite tangents (<see cref="Keyframe{T}.OutTangent"/> and <see cref="Keyframe{T}.InTangent"/>).</summary>
    CubicHermite = 2,
}
