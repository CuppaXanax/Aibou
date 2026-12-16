using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

/// <summary>Keyframed weights for one mesh morph target.</summary>
public sealed class MorphAnimationChannel
{
    /// <summary>Gets or sets the morph target index.</summary>
    public int MorphTargetIndex { get; init; }
    /// <summary>Gets or sets the keyframe times in seconds.</summary>
    public float[] Times { get; init; } = [];
    /// <summary>Gets or sets the weights.</summary>
    public float[] Weights { get; init; } = [];
}
