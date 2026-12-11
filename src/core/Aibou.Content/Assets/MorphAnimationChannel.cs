using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

public sealed class MorphAnimationChannel
{
    public int MorphTargetIndex { get; init; }
    public float[] Times { get; init; } = [];
    public float[] Weights { get; init; } = [];
}
