using System.Numerics;
using Aibou.Content.VirtualGeometry;
using Aibou.Rendering.Outdoors;
using Aibou.Rendering.VirtualGeometry;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class VirtualGeometryPagePoolTests
{
    [Fact]
    public void PartialChildResidencyProducesMixedCutWithoutReplacingIncompleteParentGroup()
    {
        var mesh = CreateFourRootTwoChildDag();
        var table = VirtualGeometryPageTable.Build(mesh, clustersPerPage: 1);
        var pool = new VirtualGeometryPagePool(mesh, table, table.RootPageCount + 8)
        {
            MaxLoadsPerFrame = 1
        };

        pool.UpdateStreaming(Vector3.Zero, 0, 100);
        Assert.True(pool.IsClusterSelected(8));
        Assert.Equal(4, CountSelectedAtLod(mesh, pool, 1));

        pool.UpdateStreaming(Vector3.Zero, 0, 100);
        Assert.False(pool.IsClusterSelected(8));
        Assert.True(pool.IsClusterSelected(0));
        Assert.True(pool.IsClusterSelected(1));
        Assert.True(pool.IsClusterSelected(9));
        Assert.Equal(2, CountSelectedAtLod(mesh, pool, 0));
        Assert.Equal(3, CountSelectedAtLod(mesh, pool, 1));
        Assert.InRange(pool.ResidentPageCount, table.RootPageCount, pool.MaxResidentPages);
    }

    [Fact]
    public void MixedClusterCutSelectsWithinSharedPagesAndKeepsIncompleteParent()
    {
        var mesh = CreateTwoRootSixtyFiveChildDag();
        var table = VirtualGeometryPageTable.Build(mesh, clustersPerPage: 64);
        Assert.Equal(1, table.RootPageCount);
        Assert.Equal(2, table.Pages.Count(p => p.LodLevel == 0));
        var pool = new VirtualGeometryPagePool(mesh, table, table.RootPageCount + 2)
        {
            MaxLoadsPerFrame = 1
        };

        pool.UpdateStreaming(Vector3.Zero, 0, 100);

        Assert.Equal(0, pool.DesiredLod);
        Assert.Equal(0, pool.SelectedLod);
        Assert.False(pool.IsClusterSelected(65));
        Assert.True(pool.IsClusterSelected(66));
        for (uint cluster = 0; cluster < 32; cluster++)
        {
            Assert.True(pool.IsClusterSelected(cluster));
        }
        for (uint cluster = 32; cluster < 65; cluster++)
        {
            Assert.False(pool.IsClusterSelected(cluster));
        }
    }

    [Fact]
    public void SingleLevelMeshWithoutParentMapRemainsSelected()
    {
        var mesh = new VirtualGeometryMesh
        {
            Vertices = [new(), new(), new()],
            Indices = [0, 1, 2],
            Clusters =
            [
                new VirtualClusterNode
                {
                    BoundsRadius = 1,
                    TriangleCount = 1,
                    LodLevel = 0
                }
            ],
            MaxLodLevel = 0
        };
        var table = VirtualGeometryPageTable.Build(mesh);
        var pool = new VirtualGeometryPagePool(mesh, table, table.RootPageCount);

        pool.UpdateStreaming(Vector3.Zero, 0, 100);

        Assert.True(pool.IsClusterSelected(0));
        Assert.Equal(0, pool.SelectedLod);
    }

    [Fact]
    public void SpatialRefinementFallsBackWhenCompleteGroupExceedsPageBudget()
    {
        var mesh = CreateFourRootTwoChildDag();
        var table = VirtualGeometryPageTable.Build(mesh, clustersPerPage: 1);
        var pool = new VirtualGeometryPagePool(mesh, table, table.RootPageCount + 1)
        {
            MaxLoadsPerFrame = 1
        };

        pool.UpdateStreaming(Vector3.Zero, 0, 100);

        Assert.Equal(table.RootPageCount, pool.ResidentPageCount);
        Assert.Equal(0, pool.TotalPagesLoaded);
        Assert.Equal(0, pool.PageFaultsLastFrame);
        Assert.True(pool.IsClusterSelected(8));
        Assert.False(pool.IsClusterSelected(0));
        Assert.False(pool.IsClusterSelected(1));
    }

    [Fact]
    public void ColdThreeLevelMixedCutUsesCompleteFinalFrontierWithoutResidentIntermediates()
    {
        var mesh = CreateThreeLevelNearFarDag();
        var table = VirtualGeometryPageTable.Build(mesh, clustersPerPage: 1);
        Assert.Equal(2, table.RootPageCount);
        var pool = new VirtualGeometryPagePool(mesh, table, maxResidentPages: 5)
        {
            MaxLoadsPerFrame = 8
        };

        pool.UpdateStreaming(Vector3.Zero, errorThresholdPixels: 10, projScaleY: 100);

        Assert.Equal(3, pool.PageFaultsLastFrame);
        Assert.Equal(5, pool.ResidentPageCount);
        Assert.False(pool.IsClusterSelected(5));
        Assert.False(pool.IsClusterSelected(3));
        Assert.True(pool.IsClusterSelected(0));
        Assert.True(pool.IsClusterSelected(1));
        Assert.False(pool.IsClusterSelected(2));
        Assert.False(pool.IsClusterSelected(6));
        Assert.True(pool.IsClusterSelected(4));
        Assert.Equal(-1, pool.Slot(mesh.Clusters[3].Reserved));

        long loadedBeforeViewSelection = pool.TotalPagesLoaded;
        pool.SelectView(Vector3.Zero, errorThresholdPixels: 10, projScaleY: 100, isOrthographic: false);

        Assert.True(pool.IsClusterSelected(0));
        Assert.True(pool.IsClusterSelected(1));
        Assert.True(pool.IsClusterSelected(4));
        Assert.False(pool.IsClusterSelected(3));
        Assert.False(pool.IsClusterSelected(5));
        Assert.Equal(-1, pool.Slot(mesh.Clusters[3].Reserved));
        Assert.Equal(loadedBeforeViewSelection, pool.TotalPagesLoaded);
    }

    [Fact]
    public void ConstrainedCutDoesNotThrashAndNeverExposesPartialLevels()
    {
        var terrain = OutdoorTerrain.CreateTile(0, 0, 64, 64, static (x, z) => (float)Math.Sin(x + z));
        var dag = ClusterDagBuilder.Build(terrain, 5);
        var table = VirtualGeometryPageTable.Build(dag, clustersPerPage: 4);
        Assert.True(dag.MaxLodLevel >= 2);
        int firstLevel = table.Pages.Count(p => p.LodLevel == 1);
        int leaves = table.Pages.Count(p => p.LodLevel == 0);
        Assert.True(firstLevel < leaves);
        var pool = new VirtualGeometryPagePool(dag, table, table.RootPageCount + firstLevel) { MaxLoadsPerFrame = 1 };
        for (int i = 1; i <= firstLevel; i++)
        {
            pool.UpdateStreaming(Vector3.Zero, 0, 500);
            Assert.Equal(leaves, pool.PageFaultsLastFrame);
            Assert.Equal(i == firstLevel ? 1 : dag.MaxLodLevel, pool.SelectedLod);
            Assert.Equal(table.RootPageCount + i, pool.ResidentPageCount);
        }
        Assert.True(pool.SelectedErrorPixels > 0);
        pool.MarkUploaded();
        AllocationGate.AssertZeroAllocation(() => pool.UpdateStreaming(Vector3.Zero, 0, 500));
        Assert.False(pool.IsDirty);
        Assert.Equal(0, pool.TotalPagesEvicted);
        Assert.Equal(firstLevel, pool.TotalPagesLoaded);
        Assert.Equal((ulong)table.Pages.Where(p => (pool.GpuPageFlags[(int)p.PageId] & 1) != 0)
                .Sum(p => (long)p.IndexByteCount),
            pool.ResidentIndexBytes);
        Assert.Throws<ArgumentOutOfRangeException>(() => new VirtualGeometryPagePool(dag, table, table.RootPageCount - 1));
    }

    [Fact]
    public void PerspectiveDistanceAndOrthographicScaleDriveDifferentCuts()
    {
        var dag = ClusterDagBuilder.Build(OutdoorTerrain.CreateTile(0, 0, 32, 32, static (_, _) => 0));
        var table = VirtualGeometryPageTable.Build(dag);
        var pool = new VirtualGeometryPagePool(dag, table, table.Pages.Length);
        Vector3 far = new(0, 1000000, 0);
        pool.UpdateStreaming(far, 1, 100);
        Assert.Equal(dag.MaxLodLevel, pool.SelectedLod);
        pool.UpdateStreaming(far, 1, 100, isOrthographic: true);
        Assert.Equal(0, pool.SelectedLod);
        Assert.Equal(0, pool.SelectedErrorPixels);
    }

    [Fact]
    public void PerViewSelectionDoesNotChangeFrameResidencyOrAdmissionBudget()
    {
        VirtualGeometryMesh mesh = CreateFourRootTwoChildDag();
        VirtualGeometryPageTable table = VirtualGeometryPageTable.Build(mesh, clustersPerPage: 1);
        var pool = new VirtualGeometryPagePool(mesh, table, table.Pages.Length)
        {
            MaxLoadsPerFrame = table.Pages.Length
        };
        pool.UpdateStreaming(Vector3.Zero, 1f, 100f);
        long loadedBeforeViews = pool.TotalPagesLoaded;
        int residentBeforeViews = pool.ResidentPageCount;

        pool.SelectView(new Vector3(0f, 0f, 1f), 1f, 100f, isOrthographic: false);
        int nearCutClusters = CountSelected(pool, mesh.Clusters.Length);
        pool.SelectView(new Vector3(0f, 0f, 1000000f), 1f, 100f, isOrthographic: false);
        int farCutClusters = CountSelected(pool, mesh.Clusters.Length);

        Assert.True(nearCutClusters > farCutClusters,
            "Per-view cuts should refine near views while retaining coarse clusters for distant views.");
        Assert.Equal(loadedBeforeViews, pool.TotalPagesLoaded);
        Assert.Equal(residentBeforeViews, pool.ResidentPageCount);
    }

    private static VirtualGeometryMesh CreateFourRootTwoChildDag()
    {
        var clusters = new VirtualClusterNode[12];
        var parents = new uint[12][];
        uint[] indices = new uint[clusters.Length * 3];
        for (int i = 0; i < clusters.Length; i++)
        {
            clusters[i] = new VirtualClusterNode
            {
                BoundsCenter = new Vector3(i % 4, 0, 0),
                BoundsRadius = 0.1f,
                ParentBoundsCenter = new Vector3(i % 4, 0, 0),
                ParentBoundsRadius = 0.1f,
                IndexOffset = (uint)(i * 3),
                TriangleCount = 1,
                SelfError = i < 8 ? 0 : i == 8 ? 100 : 0,
                ParentError = i < 8 ? 101 : float.MaxValue,
                LodLevel = i < 8 ? 0u : 1u,
                GroupId = (uint)(i < 8 ? i / 2 : i - 8)
            };
            indices[i * 3] = 0;
            indices[i * 3 + 1] = 1;
            indices[i * 3 + 2] = 2;
            parents[i] = i < 8 ? [(uint)(8 + i / 2)] : [];
        }
        return new VirtualGeometryMesh
        {
            Vertices = [new(), new(), new()],
            Indices = indices,
            Clusters = clusters,
            ParentClustersByCluster = parents,
            MaxLodLevel = 1
        };
    }

    private static VirtualGeometryMesh CreateTwoRootSixtyFiveChildDag()
    {
        const int leafCount = 65;
        var clusters = new VirtualClusterNode[leafCount + 2];
        var parents = new uint[clusters.Length][];
        var indices = new uint[clusters.Length * 3];
        for (int i = 0; i < clusters.Length; i++)
        {
            bool leaf = i < leafCount;
            uint root = i < 32 ? 65u : 66u;
            clusters[i] = new VirtualClusterNode
            {
                BoundsCenter = new Vector3(i < 32 ? -0.5f : 0.5f, 0, 0),
                BoundsRadius = 1,
                ParentBoundsCenter = new Vector3(i < 32 ? -0.5f : 0.5f, 0, 0),
                ParentBoundsRadius = 1,
                IndexOffset = (uint)(i * 3),
                TriangleCount = 1,
                SelfError = leaf ? 0 : i == 65 ? 100 : 0,
                ParentError = leaf ? 100 : float.MaxValue,
                LodLevel = leaf ? 0u : 1u,
                GroupId = leaf ? root : (uint)i
            };
            indices[i * 3] = 0;
            indices[i * 3 + 1] = 1;
            indices[i * 3 + 2] = 2;
            parents[i] = leaf ? [root] : [];
        }
        return new VirtualGeometryMesh
        {
            Vertices = [new(), new(), new()],
            Indices = indices,
            Clusters = clusters,
            ParentClustersByCluster = parents,
            MaxLodLevel = 1
        };
    }

    private static VirtualGeometryMesh CreateThreeLevelNearFarDag()
    {
        var clusters = new VirtualClusterNode[7];
        var parents = new uint[clusters.Length][];
        var indices = new uint[clusters.Length * 3];
        uint[] groupIds = [3, 3, 4, 5, 6, 7, 8];
        uint[] lods = [0, 0, 0, 1, 1, 2, 2];
        float[] errors = [0, 0, 0, 1, 0.001f, 1, 1];
        for (int cluster = 0; cluster < clusters.Length; cluster++)
        {
            clusters[cluster] = new VirtualClusterNode
            {
                BoundsRadius = 0,
                TriangleCount = 1,
                IndexOffset = (uint)(cluster * 3),
                SelfError = errors[cluster],
                LodLevel = lods[cluster],
                GroupId = groupIds[cluster]
            };
            indices[cluster * 3] = 0;
            indices[cluster * 3 + 1] = 1;
            indices[cluster * 3 + 2] = 2;
            parents[cluster] = cluster switch
            {
                0 or 1 => [3],
                2 => [4],
                3 => [5],
                4 => [6],
                _ => []
            };
        }
        return new VirtualGeometryMesh
        {
            Vertices = [new(), new(), new()],
            Indices = indices,
            Clusters = clusters,
            ParentClustersByCluster = parents,
            MaxLodLevel = 2
        };
    }

    [Fact]
    public void DeformedClusterBoundsDriveStreamingCutAndFrustumVisibility()
    {
        var mesh = CreateFourRootTwoChildDag();
        mesh.Clusters[8].SelfError = 1f;
        var table = VirtualGeometryPageTable.Build(mesh, clustersPerPage: 1);
        var pool = new VirtualGeometryPagePool(mesh, table, table.Pages.Length)
        {
            MaxLoadsPerFrame = 64
        };

        var cameraPos = new Vector3(0f, 0f, 50f);
        var farView = Matrix4x4.CreateLookAt(cameraPos, Vector3.Zero, Vector3.UnitY);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, 1f, 0.1f, 200f);
        var frustum = Aibou.Rendering.FrustumPlanes.FromViewProjection(farView * proj);

        // At rest (origin, distance 50), projected error 1 * 100 / 50 = 2.0 <= threshold 5.0 -> stays coarse (LOD 1).
        pool.UpdateStreaming(cameraPos, errorThresholdPixels: 5f, projScaleY: 100f, isOrthographic: false, frustum);
        Assert.Equal(1, pool.SelectedLod);
        Assert.Equal(0, pool.TotalPagesLoaded);

        // Move clusters forward toward the camera via deformed bounds (z = 48 -> distance ~2 -> error ~50 > 5.0 -> refines to LOD 0).
        var deformedClose = new Aibou.Core.Math.BoundingSphere[mesh.Clusters.Length];
        for (int i = 0; i < deformedClose.Length; i++)
        {
            deformedClose[i] = new Aibou.Core.Math.BoundingSphere(new Vector3(0f, 0f, 48f), 0.5f);
        }

        pool.UpdateStreaming(cameraPos, errorThresholdPixels: 5f, projScaleY: 100f, isOrthographic: false, frustum, deformedClose);
        Assert.Equal(0, pool.DesiredLod);
        Assert.Equal(0, pool.SelectedLod);
        Assert.True(pool.TotalPagesLoaded > 0);
    }

    private static int CountSelectedAtLod(VirtualGeometryMesh mesh, VirtualGeometryPagePool pool, uint lod)
    {
        int count = 0;
        for (int i = 0; i < mesh.Clusters.Length; i++)
        {
            if (mesh.Clusters[i].LodLevel == lod && pool.IsClusterSelected((uint)i))
            {
                count++;
            }
        }
        return count;
    }

    private static int CountSelected(VirtualGeometryPagePool pool, int clusterCount)
    {
        int count = 0;
        for (uint cluster = 0; cluster < clusterCount; cluster++)
        {
            count += pool.IsClusterSelected(cluster) ? 1 : 0;
        }
        return count;
    }
}
