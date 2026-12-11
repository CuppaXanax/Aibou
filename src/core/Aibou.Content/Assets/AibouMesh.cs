using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

public sealed class AibouMesh
{
    public string Name { get; init; } = string.Empty;
    public AibouVertex[] Vertices { get; init; } = [];
    public uint[] Indices { get; init; } = [];
    public MeshLod[] Lods { get; init; } = [];
    public BoundingBox Bounds { get; init; }
    public AibouMorphTarget[] MorphTargets { get; init; } = [];
    public long EstimatedCpuBytes => Vertices.Length * (long)Unsafe.SizeOf<AibouVertex>() + Indices.Length * 4L;
}
