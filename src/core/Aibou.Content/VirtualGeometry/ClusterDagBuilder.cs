using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Content.VirtualGeometry;

/// <summary>
/// Builds a hierarchical meshlet Cluster DAG from an <see cref="AibouMesh"/> with spatially sorted cluster groups and monotonic screen-space error bounds for crack-free GPU LOD-cut selection.
/// </summary>
public static class ClusterDagBuilder
{
    public const int MaxClusterTriangles = 124;
    public const int GroupSize = 4;

    public static VirtualGeometryMesh Build(AibouMesh sourceMesh, int maxLevels = 4)
    {
        var vertices = sourceMesh.Vertices;
        var lod0 = sourceMesh.Lods.Length > 0 ? sourceMesh.Lods[0] : null;
        int lod0Count = lod0 is not null ? (int)lod0.IndexCount : sourceMesh.Indices.Length;
        int lod0Offset = lod0 is not null ? (int)lod0.IndexOffset : 0;

        int triCount = lod0Count / 3;
        var triKeys = new (ulong Morton, uint I0, uint I1, uint I2)[triCount];
        Vector3 bMin = sourceMesh.Bounds.Min;
        Vector3 bSize = Vector3.Max(sourceMesh.Bounds.Max - bMin, new Vector3(1e-4f));

        for (int t = 0; t < triCount; t++)
        {
            uint i0 = sourceMesh.Indices[lod0Offset + t * 3 + 0];
            uint i1 = sourceMesh.Indices[lod0Offset + t * 3 + 1];
            uint i2 = sourceMesh.Indices[lod0Offset + t * 3 + 2];
            Vector3 c = (vertices[i0].Position + vertices[i1].Position + vertices[i2].Position) * (1f / 3f);
            Vector3 n = Vector3.Clamp((c - bMin) / bSize, Vector3.Zero, Vector3.One);
            uint qx = (uint)(n.X * 1023f);
            uint qy = (uint)(n.Y * 1023f);
            uint qz = (uint)(n.Z * 1023f);
            triKeys[t] = (EncodeMorton3D(qx, qy, qz), i0, i1, i2);
        }

        Array.Sort(triKeys, static (a, b) => a.Morton.CompareTo(b.Morton));

        var allIndices = new List<uint>(lod0Count * 2);
        var allClusters = new List<VirtualClusterNode>();

        var currentLevelIndices = new List<int>();
        uint nextGroupId = 1;

        for (int start = 0; start < triCount; start += MaxClusterTriangles)
        {
            int count = System.Math.Min(MaxClusterTriangles, triCount - start);
            uint idxOffset = (uint)allIndices.Count;
            for (int k = 0; k < count; k++)
            {
                allIndices.Add(triKeys[start + k].I0);
                allIndices.Add(triKeys[start + k].I1);
                allIndices.Add(triKeys[start + k].I2);
            }

            var node = CreateClusterNode(vertices, allIndices, idxOffset, (uint)count, lodLevel: 0, selfError: 0f, parentError: float.MaxValue, groupId: 0);
            currentLevelIndices.Add(allClusters.Count);
            allClusters.Add(node);
        }

        int actualMaxLod = 0;
        for (int lod = 1; lod < maxLevels && currentLevelIndices.Count > 1; lod++)
        {
            actualMaxLod = lod;
            int groupCount = (currentLevelIndices.Count + GroupSize - 1) / GroupSize;
            var groupResults = new ((uint I0, uint I1, uint I2)[] Tris, float ParentError, uint GroupId, int StartG, int CountG)[groupCount];

            // Snapshot current clusters & indices for thread-safe parallel QEM simplification
            var clustersSnapshot = allClusters.ToArray();
            var indicesSnapshot = allIndices.ToArray();
            uint baseGroupId = nextGroupId;
            nextGroupId += (uint)groupCount;

            Parallel.For(0, groupCount, gIdx =>
            {
                int gStart = gIdx * GroupSize;
                int gCount = System.Math.Min(GroupSize, currentLevelIndices.Count - gStart);
                uint groupId = baseGroupId + (uint)gIdx;

                int totalGroupTris = 0;
                float maxChildSelfError = 0f;
                for (int c = 0; c < gCount; c++)
                {
                    var child = clustersSnapshot[currentLevelIndices[gStart + c]];
                    if (child.SelfError > maxChildSelfError) maxChildSelfError = child.SelfError;
                    totalGroupTris += (int)child.TriangleCount;
                }

                var groupTris = new (uint I0, uint I1, uint I2)[totalGroupTris];
                int write = 0;
                for (int c = 0; c < gCount; c++)
                {
                    var child = clustersSnapshot[currentLevelIndices[gStart + c]];
                    for (uint t = 0; t < child.TriangleCount; t++)
                    {
                        int baseIdx = (int)(child.IndexOffset + t * 3);
                        groupTris[write++] = (indicesSnapshot[baseIdx], indicesSnapshot[baseIdx + 1], indicesSnapshot[baseIdx + 2]);
                    }
                }

                int targetTris = System.Math.Max(2, totalGroupTris / 2);
                var simplified = ClusterGroupSimplifier.Simplify(vertices, groupTris, targetTris, out float qemError);
                float parentError = System.Math.Max(maxChildSelfError + 1e-5f, qemError);
                groupResults[gIdx] = (simplified, parentError, groupId, gStart, gCount);
            });

            var nextLevelIndices = new List<int>(groupCount * 2);
            for (int gIdx = 0; gIdx < groupCount; gIdx++)
            {
                var (simplified, parentError, groupId, gStart, gCount) = groupResults[gIdx];

                for (int c = 0; c < gCount; c++)
                {
                    int childIdx = currentLevelIndices[gStart + c];
                    var child = allClusters[childIdx];
                    child.ParentError = parentError;
                    child.GroupId = groupId;
                    allClusters[childIdx] = child;
                }

                for (int start = 0; start < simplified.Length; start += MaxClusterTriangles)
                {
                    int count = System.Math.Min(MaxClusterTriangles, simplified.Length - start);
                    uint parentIdxOffset = (uint)allIndices.Count;
                    for (int k = 0; k < count; k++)
                    {
                        allIndices.Add(simplified[start + k].I0);
                        allIndices.Add(simplified[start + k].I1);
                        allIndices.Add(simplified[start + k].I2);
                    }

                    var pNode = CreateClusterNode(vertices, allIndices, parentIdxOffset, (uint)count, (uint)lod, parentError, float.MaxValue, groupId);
                    nextLevelIndices.Add(allClusters.Count);
                    allClusters.Add(pNode);
                }
            }

            currentLevelIndices = nextLevelIndices;
        }

        return new VirtualGeometryMesh
        {
            Name = sourceMesh.Name,
            Vertices = vertices,
            Indices = allIndices.ToArray(),
            Clusters = allClusters.ToArray(),
            MaxLodLevel = actualMaxLod,
            Bounds = sourceMesh.Bounds
        };
    }

    /// <summary>
    /// Evaluates the exact monotonic LOD cut condition on CPU (mirrors the GPU shader test) for diagnostics and testing.
    /// </summary>
    public static int CountCutClusters(VirtualGeometryMesh mesh, float errorThreshold)
    {
        int count = 0;
        var clusters = mesh.Clusters;
        for (int i = 0; i < clusters.Length; i++)
        {
            if (clusters[i].SelfError <= errorThreshold && clusters[i].ParentError > errorThreshold)
                count++;
        }
        return count;
    }

    private static VirtualClusterNode CreateClusterNode(
        AibouVertex[] vertices,
        List<uint> indices,
        uint indexOffset,
        uint triCount,
        uint lodLevel,
        float selfError,
        float parentError,
        uint groupId)
    {
        var box = BoundingBox.Empty;
        Vector3 avgNormal = Vector3.Zero;
        for (uint t = 0; t < triCount; t++)
        {
            int b = (int)(indexOffset + t * 3);
            var v0 = vertices[indices[b]];
            var v1 = vertices[indices[b + 1]];
            var v2 = vertices[indices[b + 2]];
            box.Encapsulate(v0.Position);
            box.Encapsulate(v1.Position);
            box.Encapsulate(v2.Position);
            avgNormal += v0.Normal + v1.Normal + v2.Normal;
        }

        var sphere = box.ToBoundingSphere();
        Vector3 coneAxis = avgNormal.LengthSquared() > 1e-6f ? Vector3.Normalize(avgNormal) : Vector3.UnitY;

        return new VirtualClusterNode
        {
            BoundsCenter = sphere.Center,
            BoundsRadius = System.Math.Max(0.01f, sphere.Radius),
            ConeAxis = coneAxis,
            ConeCutoff = -1.0f,
            IndexOffset = indexOffset,
            TriangleCount = triCount,
            SelfError = selfError,
            ParentError = parentError,
            LodLevel = lodLevel,
            GroupId = groupId
        };
    }

    private static ulong EncodeMorton3D(uint x, uint y, uint z) =>
        (SplitBy3(x) << 0) | (SplitBy3(y) << 1) | (SplitBy3(z) << 2);

    private static ulong SplitBy3(uint a)
    {
        ulong x = a & 0x3FFu;
        x = (x | (x << 32)) & 0x1F00000000FFFFUL;
        x = (x | (x << 16)) & 0x1F0000FF0000FFUL;
        x = (x | (x << 8)) & 0x100F00F00F00F00FUL;
        x = (x | (x << 4)) & 0x10C30C30C30C30C3UL;
        x = (x | (x << 2)) & 0x1249249249249249UL;
        return x;
    }
}
