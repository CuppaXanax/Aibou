using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

public sealed class AibouMorphTarget
{
    public string Name { get; init; } = string.Empty;
    public Vector3[] PositionDeltas { get; init; } = [];
    public Vector3[] NormalDeltas { get; init; } = [];
}
