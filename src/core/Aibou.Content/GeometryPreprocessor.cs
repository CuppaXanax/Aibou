using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Content.VirtualGeometry;
using Aibou.Core.Math;

namespace Aibou.Content;

/// <summary>
/// Preprocesses imported triangle meshes into level-of-detail (LOD) index ranges and bounded meshlet clusters.
/// </summary>
public static class GeometryPreprocessor
{
    /// <summary>
    /// Averages normals at identical vertex positions, including vertices split by UV or hard shading seams.
    /// </summary>
    /// <param name="mesh">The source mesh.</param>
    /// <returns>One unit-length smoothed normal per mesh vertex.</returns>
    public static Vector3[] ComputeSmoothedNormals(AibouMesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        var sums = new Dictionary<Vector3, Vector3>(mesh.Vertices.Length);
        for (int i = 0; i < mesh.Vertices.Length; i++)
        {
            AibouVertex vertex = mesh.Vertices[i];
            sums.TryGetValue(vertex.Position, out Vector3 sum);
            sums[vertex.Position] = sum + vertex.Normal;
        }

        var result = new Vector3[mesh.Vertices.Length];
        for (int i = 0; i < result.Length; i++)
        {
            Vector3 sum = sums[mesh.Vertices[i].Position];
            result[i] = sum.LengthSquared() > 1e-12f ? Vector3.Normalize(sum) : mesh.Vertices[i].Normal;
        }
        return result;
    }

    /// <summary>The constant max meshlet triangles value.</summary>
    public const int MaxMeshletTriangles = 124;

    /// <summary>Builds levels of detail and meshlets for the input geometry.</summary>
    public static AibouMesh BuildLodsAndMeshlets(
        string name,
        AibouVertex[] vertices,
        uint[] lod0Indices,
        AibouMorphTarget[]? morphTargets = null) =>
        BuildLodsAndMeshlets(name, vertices, lod0Indices, morphTargets, generateLods: true);

    internal static AibouMesh BuildLodsAndMeshlets(
        string name, AibouVertex[] vertices, uint[] lod0Indices, AibouMorphTarget[]? morphTargets, bool generateLods)
    {
        ValidateGeometryInput(name, vertices, lod0Indices, morphTargets);

        var bounds = BoundingBox.Empty;
        for (int i = 0; i < vertices.Length; i++)
        {
            bounds.Encapsulate(vertices[i].Position);
        }

        var original = new MeshLod
        {
            IndexCount = (uint)lod0Indices.Length,
            Meshlets = BuildMeshlets(vertices, lod0Indices, 0, parentError: 0f)
        };
        if (!generateLods)
        {
            return new AibouMesh
            {
                Name = name,
                Vertices = vertices,
                Indices = lod0Indices,
                Lods = [original],
                Bounds = bounds,
                MorphTargets = morphTargets ?? []
            };
        }

        // Build LOD0, LOD1 (~50%), LOD2 (~20%), and LOD3 (~6% crowd far-LOD) via watertight boundary-locked QEM simplification,
        // concatenated into a single index buffer so LOD switching requires zero buffer rebinding.
        int lod0Tris = lod0Indices.Length / 3;
        uint[] lod1Indices = SimplifyIndicesQem(vertices, lod0Indices, System.Math.Max(1, lod0Tris / 2), lockBoundaries: true, unrestrictedEdgeCap: false);
        uint[] lod2Indices = SimplifyIndicesQem(vertices, lod1Indices, System.Math.Max(1, lod0Tris / 5), lockBoundaries: false, unrestrictedEdgeCap: false);
        uint[] lod3Indices = SimplifyIndicesQem(vertices, lod2Indices, System.Math.Max(1, lod0Tris / 16), lockBoundaries: false, unrestrictedEdgeCap: true);

        var combinedIndices = new uint[lod0Indices.Length + lod1Indices.Length + lod2Indices.Length + lod3Indices.Length];
        uint offset0 = 0;
        Array.Copy(lod0Indices, 0, combinedIndices, (int)offset0, lod0Indices.Length);

        uint offset1 = (uint)lod0Indices.Length;
        Array.Copy(lod1Indices, 0, combinedIndices, (int)offset1, lod1Indices.Length);

        uint offset2 = offset1 + (uint)lod1Indices.Length;
        Array.Copy(lod2Indices, 0, combinedIndices, (int)offset2, lod2Indices.Length);

        uint offset3 = offset2 + (uint)lod2Indices.Length;
        Array.Copy(lod3Indices, 0, combinedIndices, (int)offset3, lod3Indices.Length);

        var lods = new MeshLod[]
        {
            original,
            new()
            {
                LodIndex = 1,
                MaxScreenSpaceError = 1.5f,
                IndexOffset = offset1,
                IndexCount = (uint)lod1Indices.Length,
                Meshlets = BuildMeshlets(vertices, lod1Indices, offset1, parentError: 1.5f)
            },
            new()
            {
                LodIndex = 2,
                MaxScreenSpaceError = 3.5f,
                IndexOffset = offset2,
                IndexCount = (uint)lod2Indices.Length,
                Meshlets = BuildMeshlets(vertices, lod2Indices, offset2, parentError: 3.5f)
            },
            new()
            {
                LodIndex = 3,
                MaxScreenSpaceError = 6.5f,
                IndexOffset = offset3,
                IndexCount = (uint)lod3Indices.Length,
                Meshlets = BuildMeshlets(vertices, lod3Indices, offset3, parentError: 6.5f)
            }
        };

        return new AibouMesh
        {
            Name = name,
            Vertices = vertices,
            Indices = combinedIndices,
            Lods = lods,
            Bounds = bounds,
            MorphTargets = morphTargets ?? []
        };
    }

    private static void ValidateGeometryInput(
        string name,
        AibouVertex[] vertices,
        uint[] lod0Indices,
        AibouMorphTarget[]? morphTargets)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentNullException.ThrowIfNull(lod0Indices);
        if (lod0Indices.Length % 3 != 0)
        {
            throw new ArgumentException("The index count must be divisible by three.", nameof(lod0Indices));
        }

        for (int i = 0; i < vertices.Length; i++)
        {
            AibouVertex vertex = vertices[i];
            if (!IsFinite(vertex.Position) || !IsFinite(vertex.Normal))
            {
                throw new ArgumentException($"Vertex {i} contains a non-finite position or normal.", nameof(vertices));
            }
            if (!IsFinite(vertex.BoneWeights) ||
                vertex.BoneWeights.X < 0f || vertex.BoneWeights.Y < 0f ||
                vertex.BoneWeights.Z < 0f || vertex.BoneWeights.W < 0f)
            {
                throw new ArgumentException($"Vertex {i} contains invalid skin weights.", nameof(vertices));
            }
        }

        for (int i = 0; i < lod0Indices.Length; i++)
        {
            if (lod0Indices[i] >= (uint)vertices.Length)
            {
                throw new ArgumentException($"Index {i} references a vertex outside the vertex array.", nameof(lod0Indices));
            }
        }

        if (morphTargets is null)
        {
            return;
        }
        for (int i = 0; i < morphTargets.Length; i++)
        {
            AibouMorphTarget target = morphTargets[i]
                ?? throw new ArgumentException($"Morph target {i} is null.", nameof(morphTargets));
            if ((target.PositionDeltas.Length != 0 && target.PositionDeltas.Length != vertices.Length) ||
                (target.NormalDeltas.Length != 0 && target.NormalDeltas.Length != vertices.Length))
            {
                throw new ArgumentException($"Morph target {i} deltas must be empty or match the vertex count.", nameof(morphTargets));
            }
            for (int vertex = 0; vertex < target.PositionDeltas.Length; vertex++)
            {
                if (!IsFinite(target.PositionDeltas[vertex]))
                {
                    throw new ArgumentException($"Morph target {i} has a non-finite position delta.", nameof(morphTargets));
                }
            }
            for (int vertex = 0; vertex < target.NormalDeltas.Length; vertex++)
            {
                if (!IsFinite(target.NormalDeltas[vertex]))
                {
                    throw new ArgumentException($"Morph target {i} has a non-finite normal delta.", nameof(morphTargets));
                }
            }
        }
    }

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private static bool IsFinite(Vector4 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z) && float.IsFinite(value.W);

    private static uint[] SimplifyIndicesQem(AibouVertex[] vertices, uint[] src, int targetTris, bool lockBoundaries = true, bool unrestrictedEdgeCap = false)
    {
        int triCount = src.Length / 3;
        // Never simplify low-poly meshes (e.g., 12-triangle cubes) where collapsing edges breaks silhouettes.
        if (triCount < 128 || triCount <= targetTris)
        {
            return (uint[])src.Clone();
        }

        float maxEdgeLen = 0f;
        var tris = new (uint I0, uint I1, uint I2)[triCount];
        for (int t = 0; t < triCount; t++)
        {
            int b = t * 3;
            uint i0 = src[b], i1 = src[b + 1], i2 = src[b + 2];
            tris[t] = (i0, i1, i2);
            Vector3 p0 = vertices[i0].Position;
            Vector3 p1 = vertices[i1].Position;
            Vector3 p2 = vertices[i2].Position;
            float e0 = Vector3.Distance(p0, p1);
            float e1 = Vector3.Distance(p1, p2);
            float e2 = Vector3.Distance(p2, p0);
            if (e0 > maxEdgeLen)
            {
                maxEdgeLen = e0;
            }

            if (e1 > maxEdgeLen)
            {
                maxEdgeLen = e1;
            }

            if (e2 > maxEdgeLen)
            {
                maxEdgeLen = e2;
            }
        }

        // Prevent near LOD collapses from stretching giant sliver triangles across garments/limbs; allow far crowd LOD3 full freedom.
        float collapseEdgeCap = !unrestrictedEdgeCap && maxEdgeLen > 1e-5f ? maxEdgeLen * 2.2f : float.PositiveInfinity;
        var simplified = ClusterGroupSimplifier.Simplify(vertices, tris, targetTris, out _, collapseEdgeCap, lockBoundaries);
        if (simplified.Length == 0)
        {
            return (uint[])src.Clone();
        }

        var result = new uint[simplified.Length * 3];
        for (int t = 0; t < simplified.Length; t++)
        {
            int b = t * 3;
            result[b] = simplified[t].I0;
            result[b + 1] = simplified[t].I1;
            result[b + 2] = simplified[t].I2;
        }
        return result;
    }

    private static MeshletCluster[] BuildMeshlets(AibouVertex[] vertices, uint[] indices, uint baseIndexOffset, float parentError)
    {
        int triCount = indices.Length / 3;
        if (triCount == 0)
        {
            return [];
        }

        int clusterCount = (triCount + MaxMeshletTriangles - 1) / MaxMeshletTriangles;
        var clusters = new MeshletCluster[clusterCount];

        for (int c = 0; c < clusterCount; c++)
        {
            int startTri = c * MaxMeshletTriangles;
            int countTri = System.Math.Min(MaxMeshletTriangles, triCount - startTri);

            var box = BoundingBox.Empty;
            Vector3 avgNormal = Vector3.Zero;
            for (int t = 0; t < countTri; t++)
            {
                int iBase = (startTri + t) * 3;
                var v0 = vertices[indices[iBase]];
                var v1 = vertices[indices[iBase + 1]];
                var v2 = vertices[indices[iBase + 2]];
                box.Encapsulate(v0.Position);
                box.Encapsulate(v1.Position);
                box.Encapsulate(v2.Position);
                avgNormal += v0.Normal + v1.Normal + v2.Normal;
            }

            Vector3 coneAxis = avgNormal.LengthSquared() > 1e-6f ? Vector3.Normalize(avgNormal) : Vector3.UnitY;
            clusters[c] = new MeshletCluster
            {
                VertexOffset = 0,
                TriangleOffset = baseIndexOffset + (uint)(startTri * 3),
                VertexCount = (uint)System.Math.Min(64, countTri * 3),
                TriangleCount = (uint)countTri,
                Bounds = box.ToBoundingSphere(),
                ConeAxis = coneAxis,
                ConeCutoff = -1.0f, // Conservative cutoff until offline normal-cone tightening
                ParentError = parentError
            };
        }

        return clusters;
    }
}
