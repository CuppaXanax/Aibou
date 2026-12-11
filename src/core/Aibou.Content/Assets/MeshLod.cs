using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

public sealed class MeshLod
{
    public int LodIndex { get; init; }
    public float MaxScreenSpaceError { get; init; }
    public uint IndexOffset { get; init; }
    public uint IndexCount { get; init; }
    public MeshletCluster[] Meshlets { get; init; } = [];
}
