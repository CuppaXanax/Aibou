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
    public void ClusterDagBuilder_RejectsInvalidAndAnimatedInputs()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ClusterDagBuilder.Build(new AibouMesh(), maxLevels: 0));

        var triangleVertices = new[] { new AibouVertex(), new AibouVertex(), new AibouVertex() };
        Assert.Throws<ArgumentException>(() => ClusterDagBuilder.Build(new AibouMesh
        {
            Vertices = triangleVertices,
            Indices = [0, 1, 3]
        }));

        Assert.Throws<NotSupportedException>(() => ClusterDagBuilder.Build(new AibouMesh
        {
            Vertices = triangleVertices,
            Indices = [0, 1, 2],
            MorphTargets = [new AibouMorphTarget { PositionDeltas = new Vector3[3] }]
        }));

        triangleVertices[0].BoneWeights = new Vector4(1f, 0f, 0f, 0f);
        triangleVertices[0].BoneIndex0 = 1;
        Assert.Throws<NotSupportedException>(() => ClusterDagBuilder.Build(new AibouMesh
        {
            Vertices = triangleVertices,
            Indices = [0, 1, 2]
        }));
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
