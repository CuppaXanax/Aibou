using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Content.VirtualGeometry;

/// <summary>
/// Builds a hierarchical meshlet Cluster DAG from a static, skeletal, or morph-target <see cref="AibouMesh"/> with spatially sorted cluster groups and monotonic geometric error bounds.
/// </summary>
public static class ClusterDagBuilder
{
    /// <summary>The constant max cluster triangles value.</summary>
    public const int MaxClusterTriangles = 124;
    /// <summary>The constant group size value.</summary>
    public const int GroupSize = 4;

    /// <summary>Builds a hierarchical meshlet cluster DAG from the mesh's base LOD, up to <paramref name="maxLevels"/> levels.</summary>
    public static VirtualGeometryMesh Build(AibouMesh sourceMesh, int maxLevels = 4)
    {
        ArgumentNullException.ThrowIfNull(sourceMesh);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLevels);

        bool hasSkinning = ValidateMesh(sourceMesh);

        var vertices = sourceMesh.Vertices;
        var indices = sourceMesh.Indices;
        var lod0 = sourceMesh.Lods.Length > 0 ? sourceMesh.Lods[0] : null;
        uint lod0Count = lod0 is not null ? lod0.IndexCount : (uint)indices.Length;
        uint lod0Offset = lod0 is not null ? lod0.IndexOffset : 0u;
        if (lod0Count % 3 != 0)
        {
            throw new ArgumentException("The base LOD index count must be divisible by three.", nameof(sourceMesh));
        }
        if ((ulong)lod0Offset + lod0Count > (ulong)indices.Length)
        {
            throw new ArgumentException("The base LOD index range exceeds the mesh index array.", nameof(sourceMesh));
        }

        var bounds = BoundingBox.Empty;
        for (int i = 0; i < vertices.Length; i++)
        {
            bounds.Encapsulate(vertices[i].Position);
        }

        int triCount = checked((int)(lod0Count / 3));
        if (triCount == 0)
        {
            return new VirtualGeometryMesh
            {
                Name = sourceMesh.Name,
                Vertices = vertices,
                Bounds = bounds,
                MaxLodLevel = 0,
                MorphTargets = sourceMesh.MorphTargets,
                SkinInfluences = sourceMesh.SkinInfluences,
                SkinInfluenceRanges = sourceMesh.SkinInfluenceRanges,
                HeadBoneIndex = sourceMesh.HeadBoneIndex,
                HasSkinning = hasSkinning
            };
        }
        if (vertices.Length == 0)
        {
            throw new ArgumentException("A mesh with triangles must contain vertices.", nameof(sourceMesh));
        }

        Vector3 bMin = bounds.Min;
        Vector3 bSize = bounds.Max - bMin;
        if (!IsFinite(bSize))
        {
            throw new ArgumentException("Mesh bounds exceed the supported finite range.", nameof(sourceMesh));
        }
        bSize = Vector3.Max(bSize, new Vector3(1e-4f));

        var triKeys = new (ulong Morton, int Order, uint I0, uint I1, uint I2)[triCount];
        for (int t = 0; t < triCount; t++)
        {
            int index = checked((int)lod0Offset + t * 3);
            uint i0 = indices[index];
            uint i1 = indices[index + 1];
            uint i2 = indices[index + 2];
            if (i0 >= (uint)vertices.Length || i1 >= (uint)vertices.Length || i2 >= (uint)vertices.Length)
            {
                throw new ArgumentException($"Base LOD triangle {t} references a vertex outside the mesh.", nameof(sourceMesh));
            }
            if (i0 == i1 || i1 == i2 || i2 == i0)
            {
                throw new ArgumentException($"Base LOD triangle {t} contains repeated vertex indices.", nameof(sourceMesh));
            }

            Vector3 p0 = vertices[i0].Position;
            Vector3 p1 = vertices[i1].Position;
            Vector3 p2 = vertices[i2].Position;
            Vector3 center = (p0 + p1 + p2) * (1f / 3f);
            Vector3 normalized = Vector3.Clamp((center - bMin) / bSize, Vector3.Zero, Vector3.One);
            uint qx = (uint)(normalized.X * 1023f);
            uint qy = (uint)(normalized.Y * 1023f);
            uint qz = (uint)(normalized.Z * 1023f);
            triKeys[t] = (EncodeMorton3D(qx, qy, qz), t, i0, i1, i2);
        }

        Array.Sort(triKeys, static (a, b) =>
        {
            int order = a.Morton.CompareTo(b.Morton);
            return order != 0 ? order : a.Order.CompareTo(b.Order);
        });

        var allIndices = new List<uint>(checked((int)lod0Count * 2));
        var allClusters = new List<VirtualClusterNode>();
        var parentClustersByCluster = new List<uint[]>();
        var currentLevelIndices = new List<int>();
        var maxDeviationByLevel = new List<float> { 0f };
        uint nextGroupId = 1;

        for (int start = 0; start < triCount; start += MaxClusterTriangles)
        {
            int count = System.Math.Min(MaxClusterTriangles, triCount - start);
            uint indexOffset = (uint)allIndices.Count;
            for (int k = 0; k < count; k++)
            {
                allIndices.Add(triKeys[start + k].I0);
                allIndices.Add(triKeys[start + k].I1);
                allIndices.Add(triKeys[start + k].I2);
            }

            var node = CreateClusterNode(vertices, allIndices, indexOffset, (uint)count, lodLevel: 0, selfError: 0f, parentError: float.MaxValue, groupId: 0);
            currentLevelIndices.Add(allClusters.Count);
            allClusters.Add(node);
            parentClustersByCluster.Add([]);
        }

        int actualMaxLod = 0;
        for (int lod = 1; lod < maxLevels && currentLevelIndices.Count > 1; lod++)
        {
            if (lod > 1)
            {
                currentLevelIndices.Sort((a, b) =>
                {
                    Vector3 ca = allClusters[a].BoundsCenter;
                    Vector3 cb = allClusters[b].BoundsCenter;
                    int order = EncodeShiftedMorton(ca, bMin, bSize, lod).CompareTo(EncodeShiftedMorton(cb, bMin, bSize, lod));
                    return order != 0 ? order : a.CompareTo(b);
                });
            }

            int groupCount = (currentLevelIndices.Count + GroupSize - 1) / GroupSize;
            var groupResults = new ((uint I0, uint I1, uint I2)[] Tris, float Deviation, BoundingSphere GroupSphere, uint GroupId, int Start, int Count)[groupCount];

            VirtualClusterNode[] clustersSnapshot = allClusters.ToArray();
            uint[] indicesSnapshot = allIndices.ToArray();
            uint baseGroupId = nextGroupId;
            if ((ulong)nextGroupId + (uint)groupCount > uint.MaxValue)
            {
                throw new InvalidOperationException("The cluster DAG exhausted its group ID range.");
            }
            nextGroupId += (uint)groupCount;

            Parallel.For(0, groupCount, gIdx =>
            {
                int groupStart = gIdx * GroupSize;
                int groupSize = System.Math.Min(GroupSize, currentLevelIndices.Count - groupStart);
                uint groupId = baseGroupId + (uint)gIdx;

                int totalGroupTris = 0;
                var groupSphere = new BoundingSphere(
                    clustersSnapshot[currentLevelIndices[groupStart]].BoundsCenter,
                    clustersSnapshot[currentLevelIndices[groupStart]].BoundsRadius);

                for (int c = 0; c < groupSize; c++)
                {
                    var child = clustersSnapshot[currentLevelIndices[groupStart + c]];
                    totalGroupTris = checked(totalGroupTris + (int)child.TriangleCount);
                    groupSphere = MergeSpheres(groupSphere, new BoundingSphere(child.BoundsCenter, child.BoundsRadius));
                }

                var groupTris = new (uint I0, uint I1, uint I2)[totalGroupTris];
                int write = 0;
                for (int c = 0; c < groupSize; c++)
                {
                    var child = clustersSnapshot[currentLevelIndices[groupStart + c]];
                    for (uint t = 0; t < child.TriangleCount; t++)
                    {
                        int baseIndex = checked((int)(child.IndexOffset + t * 3));
                        groupTris[write++] = (indicesSnapshot[baseIndex], indicesSnapshot[baseIndex + 1], indicesSnapshot[baseIndex + 2]);
                    }
                }

                int targetTris = System.Math.Max(2, totalGroupTris / 2);
                var simplified = ClusterGroupSimplifier.Simplify(vertices, groupTris, targetTris, out _, float.PositiveInfinity);
                if (simplified.Length == 0)
                {
                    simplified = groupTris;
                }

                float deviation = MeasureConservativeGeometricError(vertices, groupTris, simplified);
                groupResults[gIdx] = (simplified, deviation, groupSphere, groupId, groupStart, groupSize);
            });

            int nextLevelClusterCount = 0;
            for (int gIdx = 0; gIdx < groupResults.Length; gIdx++)
            {
                nextLevelClusterCount = checked(nextLevelClusterCount
                    + (groupResults[gIdx].Tris.Length + MaxClusterTriangles - 1) / MaxClusterTriangles);
            }
            if (nextLevelClusterCount >= currentLevelIndices.Count)
            {
                break;
            }

            float levelMaxDeviation = 0f;
            var nextLevelIndices = new List<int>(nextLevelClusterCount);
            for (int gIdx = 0; gIdx < groupCount; gIdx++)
            {
                var (simplified, deviation, groupSphere, groupId, groupStart, groupSize) = groupResults[gIdx];
                levelMaxDeviation = MathF.Max(levelMaxDeviation, deviation);

                var newParentIndices = new uint[(simplified.Length + MaxClusterTriangles - 1) / MaxClusterTriangles];
                for (int c = 0; c < groupSize; c++)
                {
                    int childIndex = currentLevelIndices[groupStart + c];
                    var child = allClusters[childIndex];
                    child.ParentBoundsCenter = groupSphere.Center;
                    child.ParentBoundsRadius = groupSphere.Radius;
                    child.GroupId = groupId;
                    allClusters[childIndex] = child;
                }

                int parentIndex = 0;
                for (int start = 0; start < simplified.Length; start += MaxClusterTriangles)
                {
                    int count = System.Math.Min(MaxClusterTriangles, simplified.Length - start);
                    uint parentIndexOffset = (uint)allIndices.Count;
                    for (int k = 0; k < count; k++)
                    {
                        allIndices.Add(simplified[start + k].I0);
                        allIndices.Add(simplified[start + k].I1);
                        allIndices.Add(simplified[start + k].I2);
                    }

                    var parent = new VirtualClusterNode
                    {
                        BoundsCenter = groupSphere.Center,
                        BoundsRadius = groupSphere.Radius,
                        ParentBoundsCenter = groupSphere.Center,
                        ParentBoundsRadius = groupSphere.Radius,
                        IndexOffset = parentIndexOffset,
                        TriangleCount = (uint)count,
                        SelfError = 0f,
                        ParentError = float.MaxValue,
                        LodLevel = (uint)lod,
                        GroupId = groupId
                    };
                    newParentIndices[parentIndex++] = (uint)allClusters.Count;
                    nextLevelIndices.Add(allClusters.Count);
                    allClusters.Add(parent);
                    parentClustersByCluster.Add([]);
                }

                for (int c = 0; c < groupSize; c++)
                {
                    int childIndex = currentLevelIndices[groupStart + c];
                    parentClustersByCluster[childIndex] = newParentIndices;
                }
            }

            maxDeviationByLevel.Add(levelMaxDeviation);
            currentLevelIndices = nextLevelIndices;
            actualMaxLod = lod;
        }

        var levelErrors = new float[actualMaxLod + 1];
        for (int lod = 1; lod <= actualMaxLod; lod++)
        {
            float nextError = levelErrors[lod - 1] + maxDeviationByLevel[lod];
            if (!float.IsFinite(nextError))
            {
                throw new InvalidOperationException("Measured geometric error exceeds the supported finite range.");
            }
            nextError = MathF.BitIncrement(nextError);
            if (!float.IsFinite(nextError))
            {
                throw new InvalidOperationException("Measured geometric error exceeds the supported finite range.");
            }
            levelErrors[lod] = nextError;
        }

        for (int i = 0; i < allClusters.Count; i++)
        {
            ref VirtualClusterNode cluster = ref System.Runtime.InteropServices.CollectionsMarshal.AsSpan(allClusters)[i];
            int level = checked((int)cluster.LodLevel);
            cluster.SelfError = levelErrors[level];
            cluster.ParentError = level < actualMaxLod ? levelErrors[level + 1] : float.MaxValue;
        }

        uint[] finalIndices = allIndices.ToArray();
        VirtualClusterNode[] finalClusters = allClusters.ToArray();
        uint[][] finalParents = parentClustersByCluster.ToArray();
        bool isDeformable = hasSkinning || sourceMesh.MorphTargets.Length > 0;
        ClusterDeformationBounds[] deformationBounds = isDeformable
            ? BuildClusterDeformationBounds(sourceMesh, finalIndices, finalClusters, finalParents)
            : [];

        return new VirtualGeometryMesh
        {
            Name = sourceMesh.Name,
            Vertices = vertices,
            Indices = finalIndices,
            Clusters = finalClusters,
            ParentClustersByCluster = finalParents,
            MaxLodLevel = actualMaxLod,
            Bounds = bounds,
            MorphTargets = sourceMesh.MorphTargets,
            SkinInfluences = sourceMesh.SkinInfluences,
            SkinInfluenceRanges = sourceMesh.SkinInfluenceRanges,
            HeadBoneIndex = sourceMesh.HeadBoneIndex,
            HasSkinning = hasSkinning,
            ClusterDeformationBounds = deformationBounds
        };
    }

    /// <summary>
    /// Evaluates the monotonic LOD cut condition on CPU for diagnostics and testing. Generated DAGs use a single cumulative error threshold per level.
    /// </summary>
    public static int CountCutClusters(VirtualGeometryMesh mesh, float errorThreshold)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        if (!float.IsFinite(errorThreshold) || errorThreshold < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(errorThreshold));
        }

        int count = 0;
        var clusters = mesh.Clusters;
        for (int i = 0; i < clusters.Length; i++)
        {
            if (clusters[i].SelfError <= errorThreshold && clusters[i].ParentError > errorThreshold)
            {
                count++;
            }
        }
        return count;
    }

    private static bool ValidateMesh(AibouMesh mesh)
    {
        if (mesh.Vertices is null || mesh.Indices is null || mesh.Lods is null ||
            mesh.MorphTargets is null || mesh.SkinInfluences is null || mesh.SkinInfluenceRanges is null)
        {
            throw new ArgumentException("Mesh vertex, index, LOD, skinning, and morph-target arrays must be initialized.", nameof(mesh));
        }

        mesh.ValidateSkinInfluences();

        for (int t = 0; t < mesh.MorphTargets.Length; t++)
        {
            AibouMorphTarget target = mesh.MorphTargets[t]
                ?? throw new ArgumentException($"Morph target {t} is null.", nameof(mesh));
            if (target.PositionDeltas is null || target.NormalDeltas is null)
            {
                throw new ArgumentException($"Morph target {t} delta arrays must be initialized.", nameof(mesh));
            }
            if (target.PositionDeltas.Length != 0 && target.PositionDeltas.Length != mesh.Vertices.Length)
            {
                throw new ArgumentException($"Morph target {t} position deltas must be empty or match the vertex count.", nameof(mesh));
            }
            if (target.NormalDeltas.Length != 0 && target.NormalDeltas.Length != mesh.Vertices.Length)
            {
                throw new ArgumentException($"Morph target {t} normal deltas must be empty or match the vertex count.", nameof(mesh));
            }
            for (int v = 0; v < target.PositionDeltas.Length; v++)
            {
                if (!IsFinite(target.PositionDeltas[v]))
                {
                    throw new ArgumentException($"Morph target {t} has a non-finite position delta at vertex {v}.", nameof(mesh));
                }
            }
            for (int v = 0; v < target.NormalDeltas.Length; v++)
            {
                if (!IsFinite(target.NormalDeltas[v]))
                {
                    throw new ArgumentException($"Morph target {t} has a non-finite normal delta at vertex {v}.", nameof(mesh));
                }
            }
        }

        bool hasSkinning = mesh.HeadBoneIndex >= 0 ||
            mesh.SkinInfluences.Length != 0 ||
            mesh.SkinInfluenceRanges.Length != 0;

        for (int i = 0; i < mesh.Vertices.Length; i++)
        {
            AibouVertex vertex = mesh.Vertices[i];
            if (!IsFinite(vertex.Position))
            {
                throw new ArgumentException($"Vertex {i} has a non-finite position.", nameof(mesh));
            }
            if (!IsFiniteNonNegative(vertex.BoneWeights.X) ||
                !IsFiniteNonNegative(vertex.BoneWeights.Y) ||
                !IsFiniteNonNegative(vertex.BoneWeights.Z) ||
                !IsFiniteNonNegative(vertex.BoneWeights.W))
            {
                throw new ArgumentException($"Vertex {i} has invalid bone weights; weights must be finite and non-negative.", nameof(mesh));
            }
            if (vertex.BoneIndex0 != 0 || vertex.BoneIndex1 != 0 || vertex.BoneIndex2 != 0 || vertex.BoneIndex3 != 0 ||
                (vertex.BoneWeights != Vector4.Zero && vertex.BoneWeights != Vector4.UnitX))
            {
                hasSkinning = true;
            }
        }

        return hasSkinning;
    }

    private static ClusterDeformationBounds[] BuildClusterDeformationBounds(
        AibouMesh sourceMesh,
        uint[] indices,
        VirtualClusterNode[] clusters,
        uint[][] parentClustersByCluster)
    {
        int clusterCount = clusters.Length;
        int morphCount = sourceMesh.MorphTargets.Length;
        var boneSets = new HashSet<uint>[clusterCount];
        var maxWeightSums = new float[clusterCount];
        var hasZeroWeight = new bool[clusterCount];
        var morphMaxByCluster = morphCount > 0 ? new float[clusterCount][] : null;

        AibouVertex[] vertices = sourceMesh.Vertices;
        AibouSkinInfluenceRange[] skinRanges = sourceMesh.SkinInfluenceRanges;
        AibouSkinInfluence[] skinInfluences = sourceMesh.SkinInfluences;
        bool hasAuxiliarySkin = skinRanges.Length == vertices.Length && skinInfluences.Length > 0;
        var visitedVertices = new HashSet<uint>();

        for (int c = 0; c < clusterCount; c++)
        {
            var bones = new HashSet<uint>();
            float maxWeight = 0f;
            bool zeroWeight = false;
            float[]? morphMax = morphCount > 0 ? new float[morphCount] : null;
            visitedVertices.Clear();

            ref readonly VirtualClusterNode cluster = ref clusters[c];
            int cornerCount = checked((int)(cluster.TriangleCount * 3));
            for (int k = 0; k < cornerCount; k++)
            {
                uint vid = indices[cluster.IndexOffset + (uint)k];
                if (!visitedVertices.Add(vid))
                {
                    continue;
                }

                ref readonly AibouVertex vertex = ref vertices[vid];
                float weightSum = 0f;
                AccumulateInlineBone(bones, vertex.BoneIndex0, vertex.BoneWeights.X, ref weightSum);
                AccumulateInlineBone(bones, vertex.BoneIndex1, vertex.BoneWeights.Y, ref weightSum);
                AccumulateInlineBone(bones, vertex.BoneIndex2, vertex.BoneWeights.Z, ref weightSum);
                AccumulateInlineBone(bones, vertex.BoneIndex3, vertex.BoneWeights.W, ref weightSum);

                if (hasAuxiliarySkin)
                {
                    AibouSkinInfluenceRange range = skinRanges[vid];
                    for (uint r = 0; r < range.Count; r++)
                    {
                        AibouSkinInfluence inf = skinInfluences[range.Offset + r];
                        AccumulateInlineBone(bones, inf.BoneIndex, inf.Weight, ref weightSum);
                    }
                }

                if (weightSum == 0f)
                {
                    zeroWeight = true;
                }
                else if (weightSum > maxWeight)
                {
                    maxWeight = weightSum;
                }

                if (morphMax is not null)
                {
                    for (int t = 0; t < morphCount; t++)
                    {
                        Vector3[] deltas = sourceMesh.MorphTargets[t].PositionDeltas;
                        if (vid < (uint)deltas.Length)
                        {
                            float mag = deltas[vid].Length();
                            if (mag > morphMax[t])
                            {
                                morphMax[t] = mag;
                            }
                        }
                    }
                }
            }

            boneSets[c] = bones;
            maxWeightSums[c] = maxWeight;
            hasZeroWeight[c] = zeroWeight;
            if (morphMaxByCluster is not null)
            {
                morphMaxByCluster[c] = morphMax!;
            }
        }

        // Propagate child deformation bounds upward so parent clusters conservatively bound all descendants.
        for (int child = 0; child < clusterCount; child++)
        {
            uint[] parents = parentClustersByCluster[child];
            for (int p = 0; p < parents.Length; p++)
            {
                int parent = checked((int)parents[p]);
                boneSets[parent].UnionWith(boneSets[child]);
                if (maxWeightSums[child] > maxWeightSums[parent])
                {
                    maxWeightSums[parent] = maxWeightSums[child];
                }
                hasZeroWeight[parent] |= hasZeroWeight[child];
                if (morphMaxByCluster is not null)
                {
                    float[] childMorph = morphMaxByCluster[child];
                    float[] parentMorph = morphMaxByCluster[parent];
                    for (int t = 0; t < morphCount; t++)
                    {
                        if (childMorph[t] > parentMorph[t])
                        {
                            parentMorph[t] = childMorph[t];
                        }
                    }
                }
            }
        }

        var result = new ClusterDeformationBounds[clusterCount];
        for (int c = 0; c < clusterCount; c++)
        {
            uint[] boneArray = boneSets[c].Count > 0 ? boneSets[c].Order().ToArray() : [];
            ClusterMorphBound[] morphBounds = [];
            if (morphMaxByCluster is not null)
            {
                float[] morphMax = morphMaxByCluster[c];
                int nonZero = 0;
                for (int t = 0; t < morphCount; t++)
                {
                    if (morphMax[t] > 0f)
                    {
                        nonZero++;
                    }
                }
                if (nonZero > 0)
                {
                    morphBounds = new ClusterMorphBound[nonZero];
                    int write = 0;
                    for (int t = 0; t < morphCount; t++)
                    {
                        if (morphMax[t] > 0f)
                        {
                            morphBounds[write++] = new ClusterMorphBound
                            {
                                TargetIndex = (uint)t,
                                MaxDisplacement = MathF.BitIncrement(morphMax[t])
                            };
                        }
                    }
                }
            }

            result[c] = new ClusterDeformationBounds
            {
                BoneIndices = boneArray,
                MaxWeightSum = maxWeightSums[c],
                HasZeroWeightVertex = hasZeroWeight[c],
                MorphBounds = morphBounds
            };
        }

        return result;
    }

    private static void AccumulateInlineBone(HashSet<uint> bones, uint boneIndex, float weight, ref float weightSum)
    {
        if (weight > 0f)
        {
            bones.Add(boneIndex);
            weightSum += weight;
        }
    }

    private static bool IsFiniteNonNegative(float value) => float.IsFinite(value) && value >= 0f;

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
        for (uint t = 0; t < triCount; t++)
        {
            int b = checked((int)(indexOffset + t * 3));
            box.Encapsulate(vertices[indices[b]].Position);
            box.Encapsulate(vertices[indices[b + 1]].Position);
            box.Encapsulate(vertices[indices[b + 2]].Position);
        }

        var sphere = box.ToBoundingSphere();
        float radius = MathF.Max(0.01f, sphere.Radius);
        if (!IsFinite(sphere.Center) || !float.IsFinite(radius))
        {
            throw new ArgumentException("Cluster bounds exceed the supported finite range.", nameof(vertices));
        }
        radius = MathF.BitIncrement(radius);

        return new VirtualClusterNode
        {
            BoundsCenter = sphere.Center,
            BoundsRadius = radius,
            ParentBoundsCenter = sphere.Center,
            ParentBoundsRadius = radius,
            IndexOffset = indexOffset,
            TriangleCount = triCount,
            SelfError = selfError,
            ParentError = parentError,
            LodLevel = lodLevel,
            GroupId = groupId
        };
    }

    private static BoundingSphere MergeSpheres(BoundingSphere a, BoundingSphere b)
    {
        Vector3 delta = b.Center - a.Center;
        float distance = delta.Length();
        if (!float.IsFinite(distance))
        {
            throw new ArgumentException("Cluster bounds exceed the supported finite range.");
        }
        if (distance + b.Radius <= a.Radius)
        {
            return a;
        }
        if (distance + a.Radius <= b.Radius)
        {
            return b;
        }
        if (distance <= 1e-20f)
        {
            return new BoundingSphere(a.Center, MathF.BitIncrement(MathF.Max(a.Radius, b.Radius)));
        }

        float radius = (distance + a.Radius + b.Radius) * 0.5f;
        Vector3 center = a.Center + delta * ((radius - a.Radius) / distance);
        if (!IsFinite(center) || !float.IsFinite(radius))
        {
            throw new ArgumentException("Cluster bounds exceed the supported finite range.");
        }
        return new BoundingSphere(center, MathF.BitIncrement(radius));
    }

    private static float MeasureConservativeGeometricError(
        AibouVertex[] vertices,
        (uint I0, uint I1, uint I2)[] sourceTriangles,
        (uint I0, uint I1, uint I2)[] targetTriangles)
    {
        if (sourceTriangles.Length == targetTriangles.Length)
        {
            bool identical = true;
            for (int i = 0; i < sourceTriangles.Length; i++)
            {
                if (sourceTriangles[i] != targetTriangles[i])
                {
                    identical = false;
                    break;
                }
            }
            if (identical)
            {
                return 0f;
            }
        }
        if (sourceTriangles.Length == 0 || targetTriangles.Length == 0)
        {
            throw new InvalidOperationException("A non-empty cluster group must produce non-empty parent geometry.");
        }

        float sourceToTarget = MeasureVertexToSurfaceBound(vertices, sourceTriangles, targetTriangles);
        float targetToSource = MeasureVertexToSurfaceBound(vertices, targetTriangles, sourceTriangles);
        return MathF.Max(sourceToTarget, targetToSource);
    }

    private static float MeasureVertexToSurfaceBound(
        AibouVertex[] vertices,
        (uint I0, uint I1, uint I2)[] sourceTriangles,
        (uint I0, uint I1, uint I2)[] targetTriangles)
    {
        float maxEdgeLength = 0f;
        float maxVertexDistance = 0f;
        var visited = new HashSet<uint>();
        // Shared vertices have zero distance. Only collapsed vertices need triangle searches.
        foreach (var triangle in targetTriangles)
        {
            visited.Add(triangle.I0);
            visited.Add(triangle.I1);
            visited.Add(triangle.I2);
        }

        for (int i = 0; i < sourceTriangles.Length; i++)
        {
            var triangle = sourceTriangles[i];
            Vector3 a = vertices[triangle.I0].Position;
            Vector3 b = vertices[triangle.I1].Position;
            Vector3 c = vertices[triangle.I2].Position;
            maxEdgeLength = MathF.Max(maxEdgeLength, Vector3.Distance(a, b));
            maxEdgeLength = MathF.Max(maxEdgeLength, Vector3.Distance(b, c));
            maxEdgeLength = MathF.Max(maxEdgeLength, Vector3.Distance(c, a));

            MeasureVertex(triangle.I0);
            MeasureVertex(triangle.I1);
            MeasureVertex(triangle.I2);
        }

        float result = MathF.BitIncrement(maxVertexDistance + maxEdgeLength);
        if (!float.IsFinite(result))
        {
            throw new InvalidOperationException("Measured geometric error exceeds the supported finite range.");
        }
        return result;

        void MeasureVertex(uint vertexIndex)
        {
            if (!visited.Add(vertexIndex))
            {
                return;
            }

            Vector3 point = vertices[vertexIndex].Position;
            float nearestDistanceSquared = float.PositiveInfinity;
            for (int i = 0; i < targetTriangles.Length; i++)
            {
                var triangle = targetTriangles[i];
                float distanceSquared = DistanceSquaredToTriangle(
                    point,
                    vertices[triangle.I0].Position,
                    vertices[triangle.I1].Position,
                    vertices[triangle.I2].Position);
                nearestDistanceSquared = MathF.Min(nearestDistanceSquared, distanceSquared);
            }

            float distance = MathF.Sqrt(nearestDistanceSquared);
            if (!float.IsFinite(distance))
            {
                throw new InvalidOperationException("Measured geometric error exceeds the supported finite range.");
            }
            maxVertexDistance = MathF.Max(maxVertexDistance, MathF.BitIncrement(distance));
        }
    }

    private static float DistanceSquaredToTriangle(Vector3 point, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 ab = b - a;
        Vector3 ac = c - a;
        Vector3 ap = point - a;
        float d1 = Vector3.Dot(ab, ap);
        float d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0f && d2 <= 0f)
        {
            return Vector3.DistanceSquared(point, a);
        }

        Vector3 bp = point - b;
        float d3 = Vector3.Dot(ab, bp);
        float d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0f && d4 <= d3)
        {
            return Vector3.DistanceSquared(point, b);
        }

        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0f && d1 >= 0f && d3 <= 0f)
        {
            float v = d1 / (d1 - d3);
            return Vector3.DistanceSquared(point, a + v * ab);
        }

        Vector3 cp = point - c;
        float d5 = Vector3.Dot(ab, cp);
        float d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0f && d5 <= d6)
        {
            return Vector3.DistanceSquared(point, c);
        }

        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0f && d2 >= 0f && d6 <= 0f)
        {
            float w = d2 / (d2 - d6);
            return Vector3.DistanceSquared(point, a + w * ac);
        }

        float va = d3 * d6 - d5 * d4;
        if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f)
        {
            float w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
            return Vector3.DistanceSquared(point, b + w * (c - b));
        }

        float denominator = va + vb + vc;
        if (MathF.Abs(denominator) <= 1e-20f)
        {
            return MathF.Min(
                DistanceSquaredToSegment(point, a, b),
                MathF.Min(DistanceSquaredToSegment(point, b, c), DistanceSquaredToSegment(point, c, a)));
        }

        float inverse = 1f / denominator;
        float barycentricV = vb * inverse;
        float barycentricW = vc * inverse;
        return Vector3.DistanceSquared(point, a + ab * barycentricV + ac * barycentricW);
    }

    private static float DistanceSquaredToSegment(Vector3 point, Vector3 a, Vector3 b)
    {
        Vector3 edge = b - a;
        float lengthSquared = edge.LengthSquared();
        float t = lengthSquared > 1e-20f
            ? Math.Clamp(Vector3.Dot(point - a, edge) / lengthSquared, 0f, 1f)
            : 0f;
        return Vector3.DistanceSquared(point, a + edge * t);
    }

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private static ulong EncodeShiftedMorton(Vector3 center, Vector3 bMin, Vector3 bSize, int lod)
    {
        float shift = (lod & 1) == 1 ? 0.5f / (1 << System.Math.Min(lod, 6)) : 0f;
        Vector3 normalized = Vector3.Clamp((center - bMin) / bSize + new Vector3(shift), Vector3.Zero, Vector3.One);
        uint qx = (uint)(normalized.X * 1023f);
        uint qy = (uint)(normalized.Y * 1023f);
        uint qz = (uint)(normalized.Z * 1023f);
        return (lod & 1) == 1 ? EncodeMorton3D(qz, qy, qx) : EncodeMorton3D(qx, qy, qz);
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
