using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

/// <summary>Keyframed local translation, rotation, and scale tracks for one skeleton joint.</summary>
public sealed class JointAnimationChannel
{
    /// <summary>Gets or sets the joint index.</summary>
    public int JointIndex { get; init; }
    /// <summary>Gets or sets the keyframe times in seconds.</summary>
    public float[] Times { get; init; } = [];
    /// <summary>Gets or sets the translations.</summary>
    public Vector3[]? Translations { get; init; }
    /// <summary>Gets or sets the rotations.</summary>
    public Quaternion[]? Rotations { get; init; }
    /// <summary>Gets or sets the scales.</summary>
    public Vector3[]? Scales { get; init; }
}
