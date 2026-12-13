using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

/// <summary>Represents aibou animation clip.</summary>
public sealed class AibouAnimationClip
{
    /// <summary>Gets or sets the name.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Gets or sets the duration seconds.</summary>
    public float DurationSeconds { get; init; }
    /// <summary>Gets or sets the joint channels.</summary>
    public JointAnimationChannel[] JointChannels { get; init; } = [];
    /// <summary>Gets or sets the morph channels.</summary>
    public MorphAnimationChannel[] MorphChannels { get; init; } = [];
}
