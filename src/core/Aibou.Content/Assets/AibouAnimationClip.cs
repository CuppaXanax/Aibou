using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

public sealed class AibouAnimationClip
{
    public string Name { get; init; } = string.Empty;
    public float DurationSeconds { get; init; }
    public JointAnimationChannel[] JointChannels { get; init; } = [];
    public MorphAnimationChannel[] MorphChannels { get; init; } = [];
}
