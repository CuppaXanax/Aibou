using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Memory;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Outdoors;
using Aibou.Rendering.Outdoors.Pcg;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PcgOutdoorTests
{
    private static readonly AssetHandle<AibouMaterial> Material = new(1);

    [Fact]
    public void TerrainSamplingIsSeededTileScopedAndReusable()
    {
        var graph = new PcgGraph(71).SampleTerrain(1f).NoiseDensity(0.15f, 0.4f, 3)
            .FilterByAltitude(0f, 100f).TransformPoints(minimumScale: 0.75f, maximumScale: 1.25f);
        var tile = new PcgTileContext(-20, 10, 8, (_, _) => 4f);
        using var buffer = new PcgPointBuffer(4);
        graph.Execute(tile, buffer);
        PcgPoint[] first = buffer.Span.ToArray();
        graph.Execute(tile, buffer);

        Assert.Equal(first, buffer.Span.ToArray());
        Assert.NotEmpty(first);
        Assert.All(first, point =>
        {
            Assert.InRange(point.Position.X, 0f, 8f);
            Assert.InRange(point.Position.Z, 0f, 8f);
            Assert.InRange(point.Scale.X, 0.75f, 1.25f);
            Assert.Equal(4f, point.Position.Y);
        });

        using var other = new PcgPointBuffer();
        new PcgGraph(72).SampleTerrain(1f).Execute(tile, other);
        Assert.NotEqual(first.Select(p => p.Position), other.Span.ToArray().Select(p => p.Position));
    }

    [Fact]
    public void SplineSamplingExclusionAndTerrainCarvingShareSmoothSplineDistance()
    {
        var river = new PcgSpline([new Vector3(0, 0, 5), new Vector3(10, 0, 5)], catmullRom: true);
        var tile = new PcgTileContext(0, 0, 10, (_, _) => 8f);
        using var points = new PcgPointBuffer();
        new PcgGraph(9).SampleTerrain(2f, PcgSamplingMode.Grid)
            .ExcludeSpline(river, 0.9f, 1f).Execute(tile, points);
        Assert.Equal(20, points.Count);
        Assert.All(points.Span.ToArray(), point => Assert.True(MathF.Abs(point.Position.Z - 5f) > 0.9f));

        using var pathPoints = new PcgPointBuffer();
        new PcgGraph(9).SampleSpline(river, 2f).Execute(tile, pathPoints);
        Assert.True(pathPoints.Count >= 5);
        Assert.All(pathPoints.Span.ToArray(), point => Assert.Equal(PcgLayerMask.Road, point.Layers));

        var recipe = new TerrainRecipe((_, _) => 8f, Material).CarveSpline(river, 1f, 3f, 2f);
        Assert.Equal(5f, recipe.Height(5, 5), 3);
        Assert.Equal(8f, recipe.Height(5, 0), 3);
        Assert.InRange(recipe.Height(5, 3), 5f, 8f);
    }

    [Fact]
    public void OverlapPruningUsesBoundsAndBiomeFiltersRespectLayerWeights()
    {
        using var points = new PcgPointBuffer();
        var tile = new PcgTileContext(0, 0, 8, (_, _) => 2f,
            biomes: (_, _) => new TerrainBiomeWeights(0f, 1f, 0f, 0f, 0f));
        new PcgGraph(3).SampleTerrain(1f, PcgSamplingMode.Grid, boundsRadius: 0.7f)
            .FilterByBiome(PcgLayerMask.Tree).PruneOverlap(0.5f).Execute(tile, points);
        Assert.InRange(points.Count, 1, 63);
        for (int i = 0; i < points.Count; i++)
        {
            for (int j = i + 1; j < points.Count; j++)
            {
                float minDistance = points.Span[i].BoundsRadius + points.Span[j].BoundsRadius;
                Assert.True(Vector2.Distance(new(points.Span[i].Position.X, points.Span[i].Position.Z),
                    new(points.Span[j].Position.X, points.Span[j].Position.Z)) >= minDistance);
            }
        }

        new PcgGraph(3).SampleTerrain(1f, PcgSamplingMode.Grid)
            .FilterByBiome(PcgLayerMask.Rock).Execute(tile, points);
        Assert.Empty(points.Span.ToArray());
    }

    [Fact]
    public void DifferenceFiltersHigherPriorityBoundsAndSlopeUsesSampleNormals()
    {
        using var blockers = new PcgPointBuffer();
        blockers.Add(new PcgPoint(new Vector3(2.5f, 2f, 2.5f), Vector3.UnitY,
            Vector3.Zero, Vector3.One, 1f, 3f, PcgLayerMask.Rock, 1));
        using var points = new PcgPointBuffer();
        var tile = new PcgTileContext(0, 0, 10, (_, _) => 2f,
            normal: (_, _) => Vector3.UnitX);
        new PcgGraph(8).SampleTerrain(5f, PcgSamplingMode.Grid)
            .FilterBySlope(0.9f, 1f).Difference(blockers, 0.5f).Execute(tile, points);
        Assert.Equal(3, points.Count);
        Assert.All(points.Span.ToArray(), point => Assert.Equal(Vector3.UnitX, point.Normal));
    }

    [Fact]
    public void TransformPointsAlignsInstancesToTheSampledSurfaceNormal()
    {
        Vector3 normal = Vector3.Normalize(new Vector3(0.35f, 0.8f, -0.45f));
        var tile = new PcgTileContext(0, 0, 1, (_, _) => 0f, normal: (_, _) => normal);
        using var points = new PcgPointBuffer();
        new PcgGraph(23).SampleTerrain(1f, PcgSamplingMode.Grid)
            .TransformPoints(alignToNormal: true).Execute(tile, points);
        PcgPoint point = Assert.Single(points.Span.ToArray());
        Quaternion rotation = Quaternion.CreateFromYawPitchRoll(point.Rotation.Y, point.Rotation.X, point.Rotation.Z);
        Assert.InRange(Vector3.Distance(normal, Vector3.Transform(Vector3.UnitY, rotation)), 0f, 1e-5f);
    }

    [Fact]
    public void WaterSamplingMatchesOpticsAndDescriptorProvidesFlowShorelineAndCoverage()
    {
        var spline = new PcgSpline([new Vector3(0, 0, 4), new Vector3(20, 0, 4)]);
        var river = WaterBodyDescriptor.River(spline, 2f, 12f, new Vector2(1.5f, -0.25f));
        var water = new WaterSurface().WithWaves(1.2f, 0.75f).WithFoam(1f, Vector3.One);
        var inside = water.SampleWaterSurface(10, 4, 3f, depth: 0.25f, body: river);
        (float offset, Vector3 normal) = water.Sample(10, 4, 3f);
        Assert.Equal(12f + offset, inside.Height, 5);
        Assert.InRange(Vector3.Distance(normal, inside.Normal), 0f, 1e-6f);
        Assert.Equal(new Vector3(1.5f, inside.FlowVelocity.Y, -0.25f), inside.FlowVelocity);
        Assert.InRange(inside.ShorelineFoam, 0f, 1f);
        Assert.Equal(0f, inside.UnderwaterBlend);
        Assert.True(water.SampleWaterSurface(10, 4, 3f, body: river, cameraHeight: 10f).UnderwaterBlend > 0.5f);

        var outside = water.SampleWaterSurface(10, 10, 3f, depth: 0f, body: river);
        Assert.Equal(12f, outside.Height);
        Assert.Equal(Vector3.Zero, outside.FlowVelocity);
    }

    [Fact]
    public void LayeredSculptingInvalidatesAffectedTilesAndPcgStreamEvictsInstances()
    {
        var stack = new TerrainLayerStack((_, _) => 0f, 10f);
        List<(long X, long Z)> dirtied = [];
        stack.TileDirtied += (x, z) => dirtied.Add((x, z));
        stack.AddStamp(new TerrainStamp(5, 5, 3, TerrainStampMode.Raise, 2, falloff: 1));
        Assert.Equal(1, stack.Revision);
        Assert.Contains((0L, 0L), dirtied);
        Assert.Equal(2f, stack.Height(5, 5));

        using (var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker()))
        {
            AssetHandle<AibouMaterial> ground = content.RegisterMaterial(new AibouMaterial());
            var terrainScene = new RenderScene(4);
            terrainScene.Camera.Position = Vector3.Zero;
            using var terrainStream = new TerrainStream(new TerrainRecipe(stack.Height, ground),
                content, terrainScene, 10, 4, 0, 0);
            Assert.Equal(1, terrainStream.Update());
            stack.TileDirtied += terrainStream.InvalidateTile;
            stack.AddStamp(new TerrainStamp(5, 5, 2, TerrainStampMode.Lower, 0.5f));
            Assert.Equal(1, terrainStream.Update());
            Assert.Equal(0, terrainStream.Update());
        }

        var mesh = new AssetHandle<AibouMesh>(2);
        var scene = new RenderScene(32);
        var graph = new PcgGraph(42).SampleTerrain(5f, PcgSamplingMode.Grid);
        using var stream = new PcgTileStream(10, 0, graph, scene, mesh, Material, stack.Height);
        stream.Update(Vector3.Zero, default(WorldOrigin));
        Assert.Equal(1, stream.ResidentCount);
        Assert.Equal(4, scene.ActiveInstanceCount);
        stream.Update(new Vector3(10, 0, 0), default);
        Assert.Equal(1, stream.ResidentCount);
        Assert.Equal(4, scene.ActiveInstanceCount);
        stream.Dispose();
        Assert.Equal(0, scene.ActiveInstanceCount);
    }
}
