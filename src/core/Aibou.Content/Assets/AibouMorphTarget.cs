using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

/// <summary>Represents aibou morph target.</summary>
public sealed class AibouMorphTarget
{
    /// <summary>Gets or sets the name.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Gets or sets the position deltas.</summary>
    public Vector3[] PositionDeltas { get; init; } = [];
    /// <summary>Gets or sets the normal deltas.</summary>
    public Vector3[] NormalDeltas { get; init; } = [];
}
