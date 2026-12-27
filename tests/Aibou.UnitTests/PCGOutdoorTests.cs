using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Memory;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Outdoors;
using Aibou.Rendering.Outdoors.PCG;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PCGOutdoorTests
{
    private static readonly AssetHandle<AibouMaterial> Material = new(1);

    [Fact]
    public void FluentStagesRunInDeclaredOrderAndSupportCustomOperators()
    {
        using var points = new PCGPointBuffer();
        var tile = new PCGTileContext(0, 0, 4, (_, _) => 3f);
        var custom = new DensityOperator();
        new PCGGraph(14)
            .SampleTerrain(2f, PCGSamplingMode.Grid)
            .Where(point => point.Position.X < 2f)
            .Select(point =>
            {
                Vector3 position = point.Position;
                position.X += 10f;
                point.Position = position;
                return point;
            })
            .SampleTerrain(4f, PCGSamplingMode.Grid)
            .Where((point, context) => context.Size == 4f && point.Position.X < 20f)
            .Select((point, context) =>
            {
                Vector3 position = point.Position;
                position.Y += (float)context.X;
                point.Position = position;
                return point;
            })
            .AddOperator(custom)
            .Process((buffer, _) =>
            {
                for (int i = 0; i < buffer.Count; i++)
                {
                    buffer.Span[i].Density *= 2f;
                }
            })
            .Execute(tile, points);

        Assert.Equal(3, points.Count);
        Assert.Equal(new[] { 11f, 11f, 2f }, points.Span.ToArray().Select(p => p.Position.X));
        Assert.All(points.Span.ToArray(), point => Assert.Equal(2f, point.Density));
        Assert.Equal(1, custom.CallCount);
    }

    [Fact]
    public void NoiseDensityUsesContinuousGlobalWorldCoordinatesAcrossTileEdges()
    {
        const float tileSize = 8f;
        var graph = new PCGGraph(197).SampleTerrain(0.5f, PCGSamplingMode.Grid)
            .NoiseDensity(0.37f, amplitude: 1f, octaves: 4);
        var pointsBySeed = new Dictionary<uint, float>();
        foreach ((double x, double z) in new[] { (0d, 0d), (tileSize, 0d), (0d, tileSize), (tileSize, tileSize) })
        {
            using var points = new PCGPointBuffer();
            graph.Execute(new PCGTileContext(x, z, tileSize, (_, _) => 0f), points);
            foreach (PCGPoint point in points.Span)
            {
                pointsBySeed.Add(point.Seed, point.Density);
            }
        }

        using var whole = new PCGPointBuffer();
        graph.Execute(new PCGTileContext(0, 0, tileSize * 2, (_, _) => 0f), whole);
        Assert.Equal(whole.Count, pointsBySeed.Count);
        foreach (PCGPoint point in whole.Span)
        {
            Assert.Equal(point.Density, pointsBySeed[point.Seed]);
        }
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    public void OverlapPruningIsSeamSafeAcrossHorizontalVerticalAndDiagonalTiles(int neighborX, int neighborZ)
    {
        const float tileSize = 6f;
        const float minimumDistance = 0.35f;
        const float boundsRadius = 0.55f;
        var graph = new PCGGraph(913)
            .SampleTerrain(0.73f, PCGSamplingMode.Jittered, boundsRadius: boundsRadius)
            .NoiseDensity(0.2f, 0.4f)
            .PruneOverlap(minimumDistance);
        List<(double X, double Z)> placements = [];
        foreach ((int x, int z) in new[] { (0, 0), (neighborX, neighborZ) })
        {
            using var points = new PCGPointBuffer();
            graph.Execute(new PCGTileContext(x * tileSize, z * tileSize, tileSize, (_, _) => 0f), points);
            placements.AddRange(points.Span.ToArray().Select(point =>
                ((double)x * tileSize + point.Position.X, (double)z * tileSize + point.Position.Z)));
        }

        Assert.True(placements.Count > 0);
        float requiredDistance = MathF.Max(minimumDistance, boundsRadius * 2f);
        for (int i = 0; i < placements.Count; i++)
        {
            for (int j = i + 1; j < placements.Count; j++)
            {
                double dx = placements[i].X - placements[j].X;
                double dz = placements[i].Z - placements[j].Z;
                Assert.True(dx * dx + dz * dz >= requiredDistance * requiredDistance,
                    $"Overlapping placements at {placements[i]} and {placements[j]}.");
            }
        }
    }

    [Fact]
    public void TileStreamSupportsCustomSpawnerAndEvictsItsBatch()
    {
        var spawner = new RecordingSpawner();
        var stream = new PCGTileStream(4f, 0, new PCGGraph(2).SampleTerrain(2f, PCGSamplingMode.Grid),
            spawner, (_, _) => 0f);
        stream.Update(Vector3.Zero, default);

        Assert.Equal(1, spawner.SpawnCount);
        Assert.Equal(4, spawner.PointCount);
        stream.Dispose();
        Assert.Equal(1, spawner.EvictCount);
        Assert.Equal(1, spawner.DisposeCount);
    }

    [Fact]
    public void CustomOperatorCanChangeTheLivePointCount()
    {
        using var points = new PCGPointBuffer();
        new PCGGraph(8).SampleTerrain(1f, PCGSamplingMode.Grid)
            .AddOperator(new RemoveLastPointOperator())
            .Execute(new PCGTileContext(0, 0, 2, (_, _) => 0f), points);

        Assert.Equal(3, points.Count);
    }

    [Fact]
    public void WeightedPrototypeSpawnerIsDeterministicAndFollowsWeights()
    {
        var meshA = new AssetHandle<AibouMesh>(21);
        var meshB = new AssetHandle<AibouMesh>(22);
        var points = Enumerable.Range(0, 1200)
            .Select(i => new PCGPoint(new Vector3(i, 0, 0), Vector3.UnitY, Vector3.Zero, Vector3.One,
                1f, 0f, PCGLayerMask.Tree, unchecked((uint)i * 7919u)))
            .ToArray();
        var prototypes = new[]
        {
            new PCGWeightedPrototype(meshA, Material, 1f),
            new PCGWeightedPrototype(meshB, Material, 3f)
        };
        var sceneA = new RenderScene(points.Length);
        var sceneB = new RenderScene(points.Length);
        var spawnerA = new PCGWeightedPrototypeSpawner(sceneA, prototypes);
        var spawnerB = new PCGWeightedPrototypeSpawner(sceneB, prototypes);
        var tile = new PCGTileContext(0, 0, points.Length, (_, _) => 0f);
        using IPCGSpawnBatch batchA = spawnerA.Spawn(points, in tile);
        using IPCGSpawnBatch batchB = spawnerB.Spawn(points, in tile);
        AssetHandle<AibouMesh>[] selectionA = sceneA.GetInstancesSpan().ToArray().Select(instance => instance.Mesh).ToArray();
        AssetHandle<AibouMesh>[] selectionB = sceneB.GetInstancesSpan().ToArray().Select(instance => instance.Mesh).ToArray();

        Assert.Equal(selectionA, selectionB);
        double shareB = selectionA.Count(mesh => mesh == meshB) / (double)selectionA.Length;
        Assert.InRange(shareB, 0.70, 0.80);
        batchA.Evict();
        batchB.Evict();
        Assert.Equal(0, sceneA.ActiveInstanceCount);
        Assert.Equal(0, sceneB.ActiveInstanceCount);
    }

    private sealed class DensityOperator : IPCGOperator
    {
        public int CallCount { get; private set; }

        public void Execute(PCGPointBuffer points, in PCGTileContext context)
        {
            CallCount++;
            for (int i = 0; i < points.Count; i++)
            {
                points.Span[i].Density = 1f;
            }
        }
    }

    private sealed class RemoveLastPointOperator : IPCGOperator
    {
        public void Execute(PCGPointBuffer points, in PCGTileContext context) => points.Count--;
    }

    private sealed class RecordingSpawner : IPCGSpawner
    {
        public int SpawnCount { get; private set; }
        public int PointCount { get; private set; }
        public int EvictCount { get; private set; }
        public int DisposeCount { get; private set; }

        public IPCGSpawnBatch Spawn(ReadOnlySpan<PCGPoint> points, in PCGTileContext context)
        {
            SpawnCount++;
            PointCount = points.Length;
            return new RecordingBatch(this);
        }

        private sealed class RecordingBatch(RecordingSpawner owner) : IPCGSpawnBatch
        {
            public void Evict() => owner.EvictCount++;
            public void Dispose() => owner.DisposeCount++;
        }
    }

    [Fact]
    public void TerrainSamplingIsSeededTileScopedAndReusable()
    {
        var graph = new PCGGraph(71).SampleTerrain(1f).NoiseDensity(0.15f, 0.4f, 3)
            .FilterByAltitude(0f, 100f).TransformPoints(minimumScale: 0.75f, maximumScale: 1.25f);
        var tile = new PCGTileContext(-20, 10, 8, (_, _) => 4f);
        using var buffer = new PCGPointBuffer(4);
        graph.Execute(tile, buffer);
        PCGPoint[] first = buffer.Span.ToArray();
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

        using var other = new PCGPointBuffer();
        new PCGGraph(72).SampleTerrain(1f).Execute(tile, other);
        Assert.NotEqual(first.Select(p => p.Position), other.Span.ToArray().Select(p => p.Position));
    }

    [Fact]
    public void SplineSamplingExclusionAndTerrainCarvingShareSmoothSplineDistance()
    {
        var river = new PCGSpline([new Vector3(0, 0, 5), new Vector3(10, 0, 5)], catmullRom: true);
        var tile = new PCGTileContext(0, 0, 10, (_, _) => 8f);
        using var points = new PCGPointBuffer();
        new PCGGraph(9).SampleTerrain(2f, PCGSamplingMode.Grid)
            .ExcludeSpline(river, 0.9f, 1f).Execute(tile, points);
        Assert.Equal(20, points.Count);
        Assert.All(points.Span.ToArray(), point => Assert.True(MathF.Abs(point.Position.Z - 5f) > 0.9f));

        using var pathPoints = new PCGPointBuffer();
        new PCGGraph(9).SampleSpline(river, 2f).Execute(tile, pathPoints);
        Assert.True(pathPoints.Count >= 5);
        Assert.All(pathPoints.Span.ToArray(), point => Assert.Equal(PCGLayerMask.Road, point.Layers));

        var recipe = new TerrainRecipe((_, _) => 8f, Material).CarveSpline(river, 1f, 3f, 2f);
        Assert.Equal(5f, recipe.Height(5, 5), 3);
        Assert.Equal(8f, recipe.Height(5, 0), 3);
        Assert.InRange(recipe.Height(5, 3), 5f, 8f);
    }

    [Fact]
    public void OverlapPruningUsesBoundsAndBiomeFiltersRespectLayerWeights()
    {
        using var points = new PCGPointBuffer();
        var tile = new PCGTileContext(0, 0, 8, (_, _) => 2f,
            biomes: (_, _) => new TerrainBiomeWeights(0f, 1f, 0f, 0f, 0f));
        new PCGGraph(3).SampleTerrain(1f, PCGSamplingMode.Grid, boundsRadius: 0.7f)
            .FilterByBiome(PCGLayerMask.Tree).PruneOverlap(0.5f).Execute(tile, points);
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

        new PCGGraph(3).SampleTerrain(1f, PCGSamplingMode.Grid)
            .FilterByBiome(PCGLayerMask.Rock).Execute(tile, points);
        Assert.Empty(points.Span.ToArray());
    }

    [Fact]
    public void DifferenceFiltersHigherPriorityBoundsAndSlopeUsesSampleNormals()
    {
        using var blockers = new PCGPointBuffer();
        blockers.Add(new PCGPoint(new Vector3(2.5f, 2f, 2.5f), Vector3.UnitY,
            Vector3.Zero, Vector3.One, 1f, 3f, PCGLayerMask.Rock, 1));
        using var points = new PCGPointBuffer();
        var tile = new PCGTileContext(0, 0, 10, (_, _) => 2f,
            normal: (_, _) => Vector3.UnitX);
        new PCGGraph(8).SampleTerrain(5f, PCGSamplingMode.Grid)
            .FilterBySlope(0.9f, 1f).Difference(blockers, 0.5f).Execute(tile, points);
        Assert.Equal(3, points.Count);
        Assert.All(points.Span.ToArray(), point => Assert.Equal(Vector3.UnitX, point.Normal));
    }

    [Fact]
    public void TransformPointsAlignsInstancesToTheSampledSurfaceNormal()
    {
        Vector3 normal = Vector3.Normalize(new Vector3(0.35f, 0.8f, -0.45f));
        var tile = new PCGTileContext(0, 0, 1, (_, _) => 0f, normal: (_, _) => normal);
        using var points = new PCGPointBuffer();
        new PCGGraph(23).SampleTerrain(1f, PCGSamplingMode.Grid)
            .TransformPoints(alignToNormal: true).Execute(tile, points);
        PCGPoint point = Assert.Single(points.Span.ToArray());
        Quaternion rotation = Quaternion.CreateFromYawPitchRoll(point.Rotation.Y, point.Rotation.X, point.Rotation.Z);
        Assert.InRange(Vector3.Distance(normal, Vector3.Transform(Vector3.UnitY, rotation)), 0f, 1e-5f);
    }

    [Fact]
    public void WaterSamplingMatchesOpticsAndDescriptorProvidesFlowShorelineAndCoverage()
    {
        var spline = new PCGSpline([new Vector3(0, 0, 4), new Vector3(20, 0, 4)]);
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
    public void LayeredSculptingInvalidatesAffectedTilesAndPCGStreamEvictsInstances()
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
        var graph = new PCGGraph(42).SampleTerrain(5f, PCGSamplingMode.Grid);
        using var stream = new PCGTileStream(10, 0, graph, scene, mesh, Material, stack.Height);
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
