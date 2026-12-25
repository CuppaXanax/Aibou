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
        Assert.Equal((ulong)table.Pages.Where(p => p.IsRootPage || p.LodLevel == 1).Sum(p => (long)p.IndexByteCount),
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
}
