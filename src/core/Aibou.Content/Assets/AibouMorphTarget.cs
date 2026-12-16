using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

/// <summary>Named mesh deformation containing per-vertex position and optional normal deltas.</summary>
public sealed class AibouMorphTarget
{
    /// <summary>Gets or sets the morph target's display name.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Gets or sets the position deltas.</summary>
    public Vector3[] PositionDeltas { get; init; } = [];
    /// <summary>Gets or sets the normal deltas.</summary>
    public Vector3[] NormalDeltas { get; init; } = [];
}
