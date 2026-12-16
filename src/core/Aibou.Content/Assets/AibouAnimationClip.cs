using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

/// <summary>Animation asset containing duration and joint-transform and morph-weight channels.</summary>
public sealed class AibouAnimationClip
{
    /// <summary>Gets or sets the clip's display name.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Gets or sets the clip duration in seconds.</summary>
    public float DurationSeconds { get; init; }
    /// <summary>Gets or sets the joint channels.</summary>
    public JointAnimationChannel[] JointChannels { get; init; } = [];
    /// <summary>Gets or sets the morph channels.</summary>
    public MorphAnimationChannel[] MorphChannels { get; init; } = [];
}
