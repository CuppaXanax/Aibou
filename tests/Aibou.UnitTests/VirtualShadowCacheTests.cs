using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Content.VirtualGeometry;
using Aibou.Rendering.VirtualGeometry;
using Xunit;

namespace Aibou.UnitTests;

public sealed class VirtualShadowCacheTests
{
    [Fact]
    public void NarrowCasterCoversLastTexelCenterOfTile()
    {
        var mesh = CreateMesh();
        mesh.Vertices[0].Position = new Vector3(7.1f, 7.1f, 3.2f) / 16;
        mesh.Vertices[1].Position = new Vector3(8.2f, 7.1f, 3.2f) / 16;
        mesh.Vertices[2].Position = new Vector3(7.1f, 8.2f, 3.2f) / 16;
        var cache = new VirtualShadowCache(mesh, Matrix4x4.Identity, 16, 8, 1, 4);
        Vector3 receiver = new(7.5f / 16, 7.5f / 16, 0.4f);
        Assert.True(cache.Request(receiver));
        Assert.Equal(1, cache.Update());
        Assert.False(cache.GetVisibility(receiver).IsVisible);
    }

    [Fact]
    public void MissingFineTileUsesCoarseFallbackThenResidentDepth()
    {
        var cache = new VirtualShadowCache(CreateMesh(), Matrix4x4.Identity,
            virtualResolution: 32, tileResolution: 8, maxResidentTiles: 2, coarseResolution: 8);
        var receiver = new Vector3(0.3f, 0.3f, 0.4f);

        var fallback = cache.GetVisibility(receiver);

        Assert.True(fallback.IsVisible);
        Assert.True(fallback.IsCoarseFallback);
        Assert.Equal(1, cache.PendingRequestCount);
        Assert.Equal(1, cache.Update());

        var resident = cache.GetVisibility(receiver);

        Assert.False(resident.IsVisible);
        Assert.True(resident.IsResident);
        Assert.Equal(0.2f, resident.OccluderDepth, precision: 4);
    }

    [Fact]
    public void RequestQueueAndResidentTilesStayBoundedAndRecoverAfterEviction()
    {
        var cache = new VirtualShadowCache(CreateMesh(), Matrix4x4.Identity,
            virtualResolution: 32, tileResolution: 8, maxResidentTiles: 1, coarseResolution: 8)
        {
            MaxLoadsPerUpdate = 8
        };

        Assert.True(cache.RequestTile(new VirtualShadowTileKey(0, 0)));
        Assert.True(cache.RequestTile(new VirtualShadowTileKey(1, 1)));
        Assert.True(cache.RequestTile(new VirtualShadowTileKey(2, 2)));
        Assert.Equal(cache.MaxPendingRequests, cache.PendingRequestCount);
        Assert.Equal(1, cache.Update());
        Assert.Equal(1, cache.ResidentTileCount);
        Assert.Equal(1, cache.TotalTilesLoaded);

        Assert.True(cache.RequestTile(new VirtualShadowTileKey(1, 1)));
        Assert.Equal(1, cache.Update());
        Assert.Equal(1, cache.ResidentTileCount);
        Assert.Equal(1, cache.TotalTilesEvicted);

        var sample = cache.GetVisibility(new Vector3(0.3f, 0.3f, 0.4f));
        Assert.True(sample.IsResident);
        Assert.False(sample.IsVisible);
    }

    [Fact]
    public void InvalidationDropsResidentDataAndAllowsTileRecovery()
    {
        var cache = new VirtualShadowCache(CreateMesh(), Matrix4x4.Identity,
            virtualResolution: 32, tileResolution: 8, maxResidentTiles: 2, coarseResolution: 8);
        var position = new Vector3(0.3f, 0.3f, 0.4f);
        cache.Request(position);
        cache.Update();
        Assert.Equal(1, cache.ResidentTileCount);

        cache.Invalidate(Matrix4x4.CreateTranslation(0.2f, 0f, 0f));

        Assert.Equal(0, cache.ResidentTileCount);
        var invalidated = cache.GetVisibility(position);
        Assert.True(invalidated.IsCoarseFallback);
        Assert.Equal(new VirtualShadowTileKey(2, 1), invalidated.Tile);
        Assert.Equal(1, cache.PendingRequestCount);

        Assert.Equal(1, cache.Update());
        Assert.True(cache.GetVisibility(position).IsResident);
    }

    private static VirtualGeometryMesh CreateMesh()
    {
        AibouVertex[] vertices =
        [
            Vertex(0.1f, 0.1f, 0.2f),
            Vertex(0.9f, 0.1f, 0.2f),
            Vertex(0.1f, 0.9f, 0.2f),
            Vertex(0.1f, 0.1f, 0.7f),
            Vertex(0.9f, 0.1f, 0.7f),
            Vertex(0.1f, 0.9f, 0.7f)
        ];
        return new VirtualGeometryMesh
        {
            Vertices = vertices,
            Indices = [0, 1, 2, 3, 4, 5],
            Clusters =
            [
                new VirtualClusterNode { IndexOffset = 0, TriangleCount = 1, LodLevel = 0 },
                new VirtualClusterNode { IndexOffset = 3, TriangleCount = 1, LodLevel = 1 }
            ],
            MaxLodLevel = 1
        };
    }

    private static AibouVertex Vertex(float x, float y, float z) => new()
    {
        Position = new Vector3(x, y, z)
    };
}
