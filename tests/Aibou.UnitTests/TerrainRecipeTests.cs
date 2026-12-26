using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Memory;
using Aibou.Rendering;
using Aibou.Rendering.Outdoors;
using Aibou.Rendering.Rays;
using Xunit;

namespace Aibou.UnitTests;

public sealed class TerrainRecipeTests
{
    private static readonly AssetHandle<AibouMaterial> Soil = new(1);
    private static readonly AssetHandle<AibouMaterial> Grass = new(2);

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    public void DifferentLodsShareEveryEdgeAndCoverTheTileExactlyOnce(int lod)
    {
        const long x = -100_000_000_000;
        var recipe = new TerrainRecipe((_, z) => (float)Math.Sin(z), Soil).Noise(3, 2, 99);
        var fine = recipe.BuildTile(x, 7, 16, 32, 0).Single().Mesh;
        var coarse = recipe.BuildTile(x + 1, 7, 16, 32, lod).Single().Mesh;
        Assert.True(coarse.Indices.Length < fine.Indices.Length / 2);
        var left = fine.Vertices.Where(v => v.Position.X == 16).OrderBy(v => v.Position.Z).ToArray();
        var right = coarse.Vertices.Where(v => v.Position.X == 0).OrderBy(v => v.Position.Z).ToArray();
        Assert.Equal(33, right.Length);
        for (int i = 0; i < left.Length; i++)
        {
            Assert.Equal(left[i].Position - 16 * Vector3.UnitX, right[i].Position);
            Assert.Equal(left[i].Normal, right[i].Normal);
            Assert.Equal(left[i].Tangent, right[i].Tangent);
        }

        Dictionary<(uint, uint), int> edges = [];
        float area = 0;
        for (int i = 0; i < coarse.Indices.Length; i += 3)
        {
            Vector3 a = coarse.Vertices[coarse.Indices[i]].Position;
            Vector3 b = coarse.Vertices[coarse.Indices[i + 1]].Position;
            Vector3 c = coarse.Vertices[coarse.Indices[i + 2]].Position;
            float triangle = Vector3.Cross(b - a, c - a).Y / 2;
            Assert.True(triangle > 0);
            area += triangle;
            for (int j = 0; j < 3; j++)
            {
                uint u = coarse.Indices[i + j], v = coarse.Indices[i + (j + 1) % 3];
                var edge = (Math.Min(u, v), Math.Max(u, v));
                edges[edge] = edges.GetValueOrDefault(edge) + 1;
            }
        }
        Assert.Equal(256, area);
        Assert.Equal(128, edges.Count(e => e.Value == 1));
        Assert.All(edges.Values, count => Assert.InRange(count, 1, 2));
    }

    [Fact]
    public void ReusableRulesPaintGroundAndScatterStableSubsetsOnTheRenderedTriangles()
    {
        static bool Meadow(TerrainSample s) => s.X > -8 && s.Slope < 0.9f;
        var baseField = new TerrainRecipe((x, _) => (float)x, Soil);
        var shaped = baseField.Shape((_, z, h) => h + (float)Math.Sin(z)).Paint(Grass, Meadow);
        var plant = OutdoorFoliage.CreatePlant(19);
        var field = shaped.Scatter(plant, Grass, 128, 44, p => Meadow(p) ? 1 : 0, 0.5f, 1.5f, 0.2f);
        var near = field.BuildTile(-1, 0, 16, 16, 0);
        var far = field.BuildTile(-1, 0, 16, 16, 2);
        var again = field.BuildTile(-1, 0, 16, 16, 0);
        Assert.Single(baseField.BuildTile(-1, 0, 16, 16, 0));
        Assert.Equal(2, near.Count(b => b.PlantCount == 0));
        Assert.InRange(far[^1].PlantCount, 1, near[^1].PlantCount - 1);
        Assert.Equal(near[^1].Mesh.Vertices, again[^1].Mesh.Vertices);
        for (int i = 0; i < far[^1].Mesh.Vertices.Length; i += plant.Vertices.Length)
        {
            Vector3 root = far[^1].Mesh.Vertices[i].Position;
            Assert.True(root.X > 8);
            Assert.Equal(root.X, near[^1].Mesh.Vertices[i].Position.X);
            Assert.Equal(root.Z, near[^1].Mesh.Vertices[i].Position.Z);
            Assert.Equal(Vector3.Zero, far[^1].Mesh.MorphTargets[0].PositionDeltas[i]);
            Assert.Equal(Vector3.Zero, far[^1].Mesh.MorphTargets[1].PositionDeltas[i]);
            Assert.Contains(far, batch => batch.PlantCount == 0 && Touches(batch.Mesh, root));
        }
    }

    private static bool Touches(AibouMesh mesh, Vector3 p)
    {
        for (int i = 0; i < mesh.Indices.Length; i += 3)
        {
            Vector3 a = mesh.Vertices[mesh.Indices[i]].Position;
            Vector3 b = mesh.Vertices[mesh.Indices[i + 1]].Position;
            Vector3 c = mesh.Vertices[mesh.Indices[i + 2]].Position;
            if (Vector3.Cross(b - a, p - a).Y >= 0 && Vector3.Cross(c - b, p - b).Y >= 0 &&
                Vector3.Cross(a - c, p - c).Y >= 0 &&
                MathF.Abs(Plane.DotCoordinate(Plane.CreateFromVertices(a, b, c), p)) < 1e-4f)
            {
                return true;
            }
        }
        return false;
    }

    [Fact]
    public void StreamReusesVersionedSlotsAndWindMovesRayGeometryWithoutMeshUploads()
    {
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        var material = content.RegisterMaterial(new AibouMaterial { ShadingModel = MaterialShadingModel.PbrMetallicRoughness });
        var scene = new RenderScene(18);
        scene.Camera.Position = Vector3.Zero;
        var field = new TerrainRecipe((_, _) => 0, material)
            .Scatter(OutdoorFoliage.CreatePlant(11), material, 6, 91, _ => 1, bend: 0.5f);
        using var stream = new TerrainStream(field, content, scene, 8, 8, 1, 1);
        Assert.Equal(9, stream.Update());
        Assert.Equal(0, stream.Update());
        var handles = scene.GetInstancesSpan().ToArray().Select(i => i.Mesh).OrderBy(h => h.Id).ToArray();
        var wind = new TerrainWind();
        var rays = new RaySceneSnapshot();
        rays.Extract(scene, content, wind);
        Assert.True(rays.UnsupportedInstances.IsEmpty);
        var calm = rays.Triangles.ToArray();
        wind.Advance(1);
        rays.Extract(scene, content, wind);
        Assert.NotEqual(calm, rays.Triangles.ToArray());
        Assert.All(handles, h => Assert.Equal(1u, content.GetMeshVersion(h)));
        scene.Camera.Position = new Vector3(-1000, 0, 2000);
        Assert.Equal(9, stream.Update());
        Assert.Equal(handles, scene.GetInstancesSpan().ToArray().Select(i => i.Mesh).OrderBy(h => h.Id));
        Assert.All(handles, h => Assert.Equal(2u, content.GetMeshVersion(h)));
        scene.ShiftOrigin(-scene.Camera.Position);
        Assert.Equal(0, stream.Update());
        scene.Camera.Position += 8 * Vector3.UnitX;
        Assert.Equal(5, stream.Update());
        stream.Dispose();
        Assert.Equal(0, scene.ActiveInstanceCount);
        Assert.Throws<ObjectDisposedException>(() => stream.Update());
        content.EvictUnused(long.MaxValue);
        Assert.All(handles, h => Assert.Equal(0u, content.GetMeshVersion(h)));
    }

    [Fact]
    public void GeneratedSlotQueuesOnlyTheLatestReplacementAndRejectsEvictedHandles()
    {
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        var handle = content.RegisterMesh(OutdoorFoliage.CreatePlant(1));
        var tile = OutdoorTerrain.CreateTile(0, 0, 16, 8, (_, _) => 1);
        content.UpdateGeneratedMesh(handle, OutdoorFoliage.CreatePlant(2));
        content.UpdateGeneratedMesh(handle, tile);
        Assert.True(content.HasGeneratedMeshUpdates);
        Assert.True(content.TryDequeueUpload(out var ticket));
        Assert.Equal(handle.Id, ticket.AssetId);
        Assert.Equal(3u, ticket.Version);
        Assert.False(content.TryDequeueUpload(out _));
        Assert.True(content.TryGetMesh(handle, out var current));
        Assert.Same(tile, current);
        content.EvictUnused(long.MaxValue);
        Assert.Throws<ArgumentException>(() => content.UpdateGeneratedMesh(handle, tile));
    }

    [Fact]
    public void RejectsInvalidGridsAndRuleResults()
    {
        var field = new TerrainRecipe((_, _) => 1, Soil);
        Assert.Throws<ArgumentOutOfRangeException>(() => field.BuildTile(0, 0, 8, 3, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => field.BuildTile(0, 0, 8, 4, 3));
        Assert.Throws<InvalidOperationException>(() =>
            field.Shape((_, _, _) => float.NaN).BuildTile(0, 0, 8, 4, 0));
        Assert.Throws<InvalidOperationException>(() =>
            field.Scatter(OutdoorFoliage.CreatePlant(1), Grass, 1, 22, _ => 1.1f).BuildTile(0, 0, 8, 4, 0));
    }
}
