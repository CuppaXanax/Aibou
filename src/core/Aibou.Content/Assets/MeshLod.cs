using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

/// <summary>Index range and meshlet set for one level of detail, with its screen-space error bound.</summary>
public sealed class MeshLod
{
    /// <summary>Gets or sets the LOD index.</summary>
    public int LodIndex { get; init; }
    /// <summary>Gets or sets the max screen space error.</summary>
    public float MaxScreenSpaceError { get; init; }
    /// <summary>Gets or sets the index offset.</summary>
    public uint IndexOffset { get; init; }
    /// <summary>Gets or sets the index count.</summary>
    public uint IndexCount { get; init; }
    /// <summary>Gets or sets the meshlets.</summary>
    public MeshletCluster[] Meshlets { get; init; } = [];
}
