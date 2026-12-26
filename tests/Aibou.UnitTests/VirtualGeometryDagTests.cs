using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Content.VirtualGeometry;
using Aibou.Rendering.VirtualGeometry;
using Xunit;

namespace Aibou.UnitTests;

public sealed class VirtualGeometryDagTests
{
    [Fact]
    public void ShearedJointBoundsContainDiagonalsBeyondTheLongestBasisAxis()
    {
        var mesh = new VirtualGeometryMesh
        {
            Clusters = [new VirtualClusterNode { BoundsRadius = 1 }],
            ClusterDeformationBounds = [new ClusterDeformationBounds { BoneIndices = [0], MaxWeightSum = 1 }]
        };
        Matrix4x4 joint = Matrix4x4.CreateTranslation(12, -4, 0);
        joint.M12 = 1;
        Vector3 corner = Vector3.Transform(Vector3.Normalize(new Vector3(1, 1, 0)), joint);
        var bounds = mesh.ComputeDeformedBounds([joint], []);
        Assert.True(Vector3.Distance(corner, bounds.Center) <= bounds.Radius);
    }

    [Fact]
    public void VisibilityConstantsRemainFortyWordsForShaderLayout()
    {
        Assert.Equal(40 * sizeof(uint), Marshal.SizeOf<VisBufferConstants>());
        Assert.Equal(29 * sizeof(uint), Marshal.OffsetOf<VisBufferConstants>(nameof(VisBufferConstants.VertexPositionsBindlessIdx)).ToInt32());
        Assert.Equal(30 * sizeof(uint), Marshal.OffsetOf<VisBufferConstants>(nameof(VisBufferConstants.DebugMode)).ToInt32());
        Assert.Equal(31 * sizeof(uint), Marshal.OffsetOf<VisBufferConstants>(nameof(VisBufferConstants.FrustumScaleX)).ToInt32());
        Assert.Equal(37 * sizeof(uint), Marshal.OffsetOf<VisBufferConstants>(nameof(VisBufferConstants.VertexColorsBindlessIdx)).ToInt32());
        Assert.Equal(64, Marshal.SizeOf<VirtualClusterNode>());
    }

    [Fact]
    public async Task ClusterDagBuilder_ProducesMonotonicMultiLevelHierarchyAndValidCuts()
    {
        var importer = new GltfAssetImporter();
        using var ms = new MemoryStream(SampleAssetGenerator.GeneratePbrGltf2Glb());
        var pkg = await importer.ImportModelAsync("sphere.glb", ms);

        var dag = ClusterDagBuilder.Build(pkg.Meshes[0], maxLevels: 4);

        Assert.True(dag.MaxLodLevel >= 1);
        Assert.True(dag.Clusters.Length > 4);
        Assert.Equal(dag.Clusters.Length, dag.ParentClustersByCluster.Length);

        // Generated levels share cumulative, monotonic error thresholds and direct ancestry.
        for (int i = 0; i < dag.Clusters.Length; i++)
        {
            var c = dag.Clusters[i];
            Assert.True(c.SelfError < c.ParentError, $"Cluster {i} violated monotonic error invariant.");
            Assert.True(float.IsFinite(c.SelfError));
            Assert.True(c.TriangleCount > 0 && c.TriangleCount <= ClusterDagBuilder.MaxClusterTriangles);

            uint[] parents = dag.ParentClustersByCluster[i];
            if (c.LodLevel == (uint)dag.MaxLodLevel)
            {
                Assert.Empty(parents);
            }
            else
            {
                Assert.NotEmpty(parents);
                foreach (uint parentIndex in parents)
                {
                    Assert.InRange(parentIndex, 0u, (uint)dag.Clusters.Length - 1);
                    Assert.Equal(c.LodLevel + 1, dag.Clusters[parentIndex].LodLevel);
                }
            }
        }

        // Every finite threshold selects one complete LOD level, never a mixed-level cut.
        foreach (float threshold in dag.Clusters.Select(c => c.SelfError).Distinct())
        {
            var selectedLevels = dag.Clusters
                .Where(c => c.SelfError <= threshold && c.ParentError > threshold)
                .Select(c => c.LodLevel)
                .Distinct()
                .ToArray();
            Assert.True(selectedLevels.Length <= 1, $"Threshold {threshold} selected multiple LOD levels.");
        }

        int fineCut = ClusterDagBuilder.CountCutClusters(dag, errorThreshold: 0.0f);
        int coarseCut = ClusterDagBuilder.CountCutClusters(dag, errorThreshold: 100.0f);
        Assert.True(fineCut > coarseCut && coarseCut >= 1);

        var table = VirtualGeometryPageTable.Build(dag, clustersPerPage: 1);
        Assert.Equal(table.Pages.Length, table.ParentPagesByPage.Length);
        for (int p = 0; p < table.Pages.Length; p++)
        {
            foreach (uint parentPage in table.ParentPagesByPage[p])
            {
                Assert.Contains((uint)p, table.ChildPagesByPage[parentPage]);
            }
        }
    }

    [Fact]
    public void VirtualGeometryPageTable_TracksEveryParentPageForSplitAndMultiLevelGroups()
    {
        var mesh = new VirtualGeometryMesh
        {
            Vertices = [new AibouVertex(), new AibouVertex(), new AibouVertex()],
            Indices = [0, 1, 2, 0, 1, 2, 0, 1, 2, 0, 1, 2, 0, 1, 2],
            Clusters =
            [
                MakeCluster(0, 0),
                    MakeCluster(3, 0),
                    MakeCluster(6, 1),
                    MakeCluster(9, 1),
                    MakeCluster(12, 2)
            ],
            ParentClustersByCluster = [[2, 3], [2, 3], [4], [4], []],
            MaxLodLevel = 2
        };

        var table = VirtualGeometryPageTable.Build(mesh, clustersPerPage: 1);

        Assert.Equal(new uint[] { 2, 3 }, table.ParentPagesByPage[0]);
        Assert.Equal(new uint[] { 2, 3 }, table.ParentPagesByPage[1]);
        Assert.Equal(new uint[] { 4 }, table.ParentPagesByPage[2]);
        Assert.Equal(new uint[] { 4 }, table.ParentPagesByPage[3]);
        Assert.Equal(2u, table.ParentPageByPage[0]);
        Assert.Equal(new uint[] { 0, 1 }, table.ChildPagesByPage[2]);
        Assert.Equal(new uint[] { 0, 1 }, table.ChildPagesByPage[3]);
        Assert.Equal(new uint[] { 2, 3 }, table.ChildPagesByPage[4]);
    }

    [Fact]
    public void ClusterDagBuilder_RejectsInvalidInputs()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ClusterDagBuilder.Build(new AibouMesh(), maxLevels: 0));

        var triangleVertices = new[] { new AibouVertex(), new AibouVertex(), new AibouVertex() };
        Assert.Throws<ArgumentException>(() => ClusterDagBuilder.Build(new AibouMesh
        {
            Vertices = triangleVertices,
            Indices = [0, 1, 3]
        }));

        Assert.Throws<ArgumentException>(() => ClusterDagBuilder.Build(new AibouMesh
        {
            Vertices = triangleVertices,
            Indices = [0, 1, 2],
            MorphTargets = [new AibouMorphTarget { PositionDeltas = new Vector3[2] }]
        }));

        Assert.Throws<ArgumentException>(() => ClusterDagBuilder.Build(new AibouMesh
        {
            Vertices = triangleVertices,
            Indices = [0, 1, 2],
            MorphTargets = [new AibouMorphTarget { PositionDeltas = [Vector3.Zero, new(float.NaN, 0f, 0f), Vector3.Zero] }]
        }));

        var badWeightVertices = new[] { new AibouVertex { BoneWeights = new Vector4(-0.5f, 1.5f, 0f, 0f) }, new AibouVertex(), new AibouVertex() };
        Assert.Throws<ArgumentException>(() => ClusterDagBuilder.Build(new AibouMesh
        {
            Vertices = badWeightVertices,
            Indices = [0, 1, 2]
        }));

        Assert.Throws<InvalidDataException>(() => ClusterDagBuilder.Build(new AibouMesh
        {
            Vertices = triangleVertices,
            Indices = [0, 1, 2],
            SkinInfluences = [new AibouSkinInfluence { BoneIndex = 4, Weight = 0.25f }]
        }));
    }

    [Fact]
    public void ClusterDagBuilder_CooksSkeletalAndMorphMeshWithConservativeDeformedBounds()
    {
        const int subdivisions = 10;
        int vertCount = (subdivisions + 1) * (subdivisions + 1);
        var vertices = new AibouVertex[vertCount];
        var indices = new uint[subdivisions * subdivisions * 6];
        var morph0 = new Vector3[vertCount];
        var morph1 = new Vector3[vertCount];
        var skinRanges = new AibouSkinInfluenceRange[vertCount];
        var skinExtras = new List<AibouSkinInfluence>();

        for (int y = 0; y <= subdivisions; y++)
        {
            for (int x = 0; x <= subdivisions; x++)
            {
                int vid = y * (subdivisions + 1) + x;
                float u = (float)x / subdivisions;
                float v = (float)y / subdivisions;
                bool useExtra = (x + y) % 2 == 0;
                uint extraOffset = (uint)skinExtras.Count;
                if (useExtra)
                {
                    skinExtras.Add(new AibouSkinInfluence { BoneIndex = 4, Weight = 0.15f });
                    skinExtras.Add(new AibouSkinInfluence { BoneIndex = 5, Weight = 0.05f });
                    skinRanges[vid] = new AibouSkinInfluenceRange { Offset = extraOffset, Count = 2 };
                }
                vertices[vid] = new AibouVertex
                {
                    Position = new(-1f + u * 2f, -1f + v * 2f, 0f),
                    Normal = Vector3.UnitZ,
                    TexCoord = new(u, v),
                    BoneIndex0 = 0,
                    BoneIndex1 = 1,
                    BoneIndex2 = 2,
                    BoneIndex3 = 3,
                    BoneWeights = useExtra
                        ? new Vector4(0.35f, 0.25f, 0.10f, 0.10f)
                        : new Vector4(0.50f, 0.30f, 0.15f, 0.05f),
                    Color = Vector4.One
                };
                morph0[vid] = new Vector3(0f, v * 0.75f, 0.25f);
                morph1[vid] = new Vector3((u - 0.5f) * 1.2f, 0f, -0.4f);
            }
        }

        int next = 0;
        for (int y = 0; y < subdivisions; y++)
        {
            for (int x = 0; x < subdivisions; x++)
            {
                uint ll = (uint)(y * (subdivisions + 1) + x);
                uint lr = ll + 1;
                uint ul = ll + (uint)subdivisions + 1;
                uint ur = ul + 1;
                indices[next++] = ll;
                indices[next++] = lr;
                indices[next++] = ur;
                indices[next++] = ll;
                indices[next++] = ur;
                indices[next++] = ul;
            }
        }

        var source = new AibouMesh
        {
            Name = "DeformableGrid",
            Vertices = vertices,
            Indices = indices,
            HeadBoneIndex = 2,
            SkinInfluences = skinExtras.ToArray(),
            SkinInfluenceRanges = skinRanges,
            MorphTargets =
            [
                new AibouMorphTarget { Name = "StretchY", PositionDeltas = morph0 },
                new AibouMorphTarget { Name = "FlareX", PositionDeltas = morph1 }
            ]
        };

        VirtualGeometryMesh dag = ClusterDagBuilder.Build(source, maxLevels: 4);

        Assert.True(dag.MaxLodLevel >= 1);
        Assert.True(dag.HasSkinning);
        Assert.True(dag.HasMorphTargets);
        Assert.True(dag.IsDeformable);
        Assert.Equal(2, dag.HeadBoneIndex);
        Assert.Equal(2, dag.MorphTargets.Length);
        Assert.Equal(skinExtras.Count, dag.SkinInfluences.Length);
        Assert.Equal(vertCount, dag.SkinInfluenceRanges.Length);
        Assert.Equal(dag.Clusters.Length, dag.ClusterDeformationBounds.Length);

        Matrix4x4[] bones =
        [
            Matrix4x4.CreateTranslation(6f, 0f, 0f),
            Matrix4x4.CreateRotationZ(0.45f) * Matrix4x4.CreateTranslation(6.5f, 1.2f, -0.3f),
            Matrix4x4.CreateScale(1.3f, 1.1f, 1.0f) * Matrix4x4.CreateTranslation(7.0f, -0.5f, 0.2f),
            Matrix4x4.CreateRotationY(-0.35f) * Matrix4x4.CreateTranslation(5.8f, 0.4f, 0.5f),
            Matrix4x4.CreateTranslation(6.2f, 1.5f, -0.6f),
            Matrix4x4.CreateTranslation(6.8f, -1.1f, 0.4f)
        ];
        float[] morphWeights = [0.85f, -0.6f];

        var meshBounds = dag.ComputeDeformedBounds(bones, morphWeights);
        for (int c = 0; c < dag.Clusters.Length; c++)
        {
            var clusterBounds = dag.ComputeDeformedClusterBounds(c, bones, morphWeights);
            ref readonly var cluster = ref dag.Clusters[c];
            for (uint corner = 0; corner < cluster.TriangleCount * 3; corner++)
            {
                int vid = (int)dag.Indices[cluster.IndexOffset + corner];
                Vector3 morphed = source.Vertices[vid].Position
                    + morph0[vid] * morphWeights[0]
                    + morph1[vid] * morphWeights[1];
                (Vector3 skinned, _) = AibouSkinning.EvaluatePosition(source, vid, bones, bones, morphed);

                float distCluster = Vector3.Distance(skinned, clusterBounds.Center);
                Assert.True(distCluster <= clusterBounds.Radius + 1e-3f,
                    $"Cluster {c} vertex {vid} escaped deformed cluster sphere ({distCluster} > {clusterBounds.Radius}).");

                float distMesh = Vector3.Distance(skinned, meshBounds.Center);
                Assert.True(distMesh <= meshBounds.Radius + 1e-3f,
                    $"Vertex {vid} escaped deformed mesh sphere ({distMesh} > {meshBounds.Radius}).");
            }
        }

        // Rest bounds centered near origin would miss a camera frustum looking at +X = 6.5,
        // whereas deformed bounds follow the bone translation into view.
        Matrix4x4 view = Matrix4x4.CreateLookAt(new Vector3(6.5f, 0f, 5f), new Vector3(6.5f, 0f, 0f), Vector3.UnitY);
        Matrix4x4 proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, 1f, 0.1f, 50f);
        var frustum = Aibou.Rendering.FrustumPlanes.FromViewProjection(view * proj);
        Assert.False(frustum.IntersectsSphere(dag.Bounds.Center, dag.Bounds.Extents.Length()));
        Assert.True(frustum.IntersectsSphere(meshBounds.Center, meshBounds.Radius));
    }

    [Fact]
    public void GeometryPreprocessor_RejectsMalformedTrianglesAndPreservesMorphTargets()
    {
        var vertices = new[] { new AibouVertex(), new AibouVertex(), new AibouVertex() };
        Assert.Throws<ArgumentException>(() =>
            GeometryPreprocessor.BuildLodsAndMeshlets("bad", vertices, [0, 1]));
        Assert.Throws<ArgumentException>(() =>
            GeometryPreprocessor.BuildLodsAndMeshlets("bad", vertices, [0, 1, 3]));

        AibouMorphTarget morph = new() { PositionDeltas = new Vector3[3] };
        AibouMesh preprocessed = GeometryPreprocessor.BuildLodsAndMeshlets("morph", vertices, [0, 1, 2], [morph]);
        Assert.Same(morph, Assert.Single(preprocessed.MorphTargets));
    }

    [Fact]
    public void VirtualGeometryPageTable_RejectsInvalidPageSizeAndMissingAncestry()
    {
        var mesh = new VirtualGeometryMesh
        {
            Indices = [0, 1, 2, 0, 1, 2],
            Clusters = [MakeCluster(0, 0), MakeCluster(3, 1)],
            MaxLodLevel = 1
        };

        Assert.Throws<ArgumentOutOfRangeException>(() => VirtualGeometryPageTable.Build(mesh, clustersPerPage: 0));
        Assert.Throws<ArgumentException>(() => VirtualGeometryPageTable.Build(mesh));
    }

    private static VirtualClusterNode MakeCluster(uint indexOffset, uint lodLevel) => new()
    {
        BoundsRadius = 1f,
        ParentBoundsRadius = 1f,
        IndexOffset = indexOffset,
        TriangleCount = 1,
        LodLevel = lodLevel,
        ParentError = float.MaxValue
    };
}
