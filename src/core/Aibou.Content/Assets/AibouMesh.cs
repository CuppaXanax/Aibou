using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

public sealed class AibouMesh
{
    /// <summary>The head joint index for this mesh's skin, or -1 when unavailable.</summary>
    public int HeadBoneIndex { get; set; } = -1;
    public string Name { get; init; } = string.Empty;
    public AibouVertex[] Vertices { get; init; } = [];
    public uint[] Indices { get; init; } = [];
    public MeshLod[] Lods { get; init; } = [];
    public BoundingBox Bounds { get; init; }
    public AibouMorphTarget[] MorphTargets { get; init; } = [];
    public long EstimatedCpuBytes => Vertices.Length * (long)Unsafe.SizeOf<AibouVertex>() + Indices.Length * 4L;
}
