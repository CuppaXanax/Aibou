using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

public sealed class JointAnimationChannel
{
    public int JointIndex { get; init; }
    public float[] Times { get; init; } = [];
    public Vector3[]? Translations { get; init; }
    public Quaternion[]? Rotations { get; init; }
    public Vector3[]? Scales { get; init; }
}
