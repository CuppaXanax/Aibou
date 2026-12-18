using System.Diagnostics;
using System.Numerics;
using Aibou.Content;
using Aibou.Content.Cooking;
using Aibou.Core.Math;
using Aibou.Levels;
using Aibou.Levels.Prefabs;
using Aibou.Levels.Streaming;
using Aibou.World;
using MemoryPack;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed partial class LevelStreamingAndPrefabTests
{
    private sealed class MemoryContentProvider : IContentProvider, ILevelContentSource
    {
        private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);

        public string Name => "Memory";
        public List<string> PrefetchedLevels { get; } = [];
        public List<string> ReleasedLevels { get; } = [];

        public void Add(string uri, byte[] bytes) => _files[uri] = bytes;

        public bool CanHandle(string uri) => _files.ContainsKey(uri);

        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            if (!_files.TryGetValue(uri, out byte[]? data))
            {
                throw new FileNotFoundException($"Memory asset not found: {uri}");
            }

            return Task.FromResult<Stream>(new MemoryStream(data, writable: false));
        }

        public Task PrefetchLevelAsync(string levelUri, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PrefetchedLevels.Add(levelUri);
            return Task.CompletedTask;
        }

        public void ReleaseLevel(string levelUri) => ReleasedLevels.Add(levelUri);
    }

    private sealed class SlowMemoryContentProvider : IContentProvider
    {
        private readonly byte[] _data;
        private readonly int _expectedOpenCount;
        private readonly TaskCompletionSource _opensReached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _openCount;

        public SlowMemoryContentProvider(byte[] data, int expectedOpenCount)
        {
            _data = data;
            _expectedOpenCount = expectedOpenCount;
        }

        public string Name => "SlowMemory";
        public bool CanHandle(string uri) => uri.StartsWith("cells/", StringComparison.Ordinal);
        public Task WaitForOpenCountAsync() => _opensReached.Task.WaitAsync(TimeSpan.FromSeconds(5));
        public void Release() => _release.TrySetResult();

        public async Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _openCount) >= _expectedOpenCount)
            {
                _opensReached.TrySetResult();
            }

            await _release.Task.WaitAsync(cancellationToken);
            return new MemoryStream(_data, writable: false);
        }
    }

    [MemoryPackable]
    private partial struct HealthComponent
    {
        public int MaxHealth;
    }

    private sealed class HealthComponentFactory : ILevelComponentFactory
    {
        public string TypeKey => "Health";

        public void Apply(Entity entity, ReadOnlySpan<byte> payload)
        {
            entity.Set(MemoryPackSerializer.Deserialize<HealthComponent>(payload));
        }
    }

    private sealed class ThrowingComponentFactory : ILevelComponentFactory
    {
        public string TypeKey => "Throw";

        public void Apply(Entity entity, ReadOnlySpan<byte> payload) =>
            throw new InvalidOperationException("Intentional component failure.");
    }

    private sealed class RecordingModelFeature : IStreamingLevelFeature
    {
        public Dictionary<EntityId, string> AppliedModels { get; } = [];

        public int Order => 0;

        public bool Handles(LevelEntityDesc desc) => !string.IsNullOrEmpty(desc.Model);

        public ValueTask ApplyAsync(Entity entity, LevelEntityDesc desc, LevelLoadContext context, CancellationToken cancellationToken)
        {
            AppliedModels[entity.Id] = desc.Model!;
            return ValueTask.CompletedTask;
        }

        public ValueTask<Action<Entity>> PrepareAsync(
            LevelEntityDesc desc,
            IContentManager? content,
            CancellationToken cancellationToken)
        {
            string model = desc.Model!;
            return ValueTask.FromResult<Action<Entity>>(entity => AppliedModels[entity.Id] = model);
        }
    }

    private sealed class PreparedMarkerFeature : IStreamingLevelFeature
    {
        public int PrepareCount { get; private set; }
        public int Order => 0;
        public bool Handles(LevelEntityDesc desc) => desc.Model == "prepared";

        public ValueTask ApplyAsync(Entity entity, LevelEntityDesc desc, LevelLoadContext context, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Prepared commits must use the prepared mutation.");

        public ValueTask<Action<Entity>> PrepareAsync(LevelEntityDesc desc, IContentManager? content, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PrepareCount++;
            return ValueTask.FromResult<Action<Entity>>(entity => entity.Set(new HealthComponent { MaxHealth = 17 }));
        }

    }

    private sealed class OwnedMarkerFeature : IStreamingLevelResourceFeature
    {
        private int _pinCount;
        public int PinCount => Volatile.Read(ref _pinCount);
        public int Order => 0;
        public bool Handles(LevelEntityDesc desc) => desc.Model == "owned";

        public ValueTask ApplyAsync(Entity entity, LevelEntityDesc desc, LevelLoadContext context, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Resource mutations must be committed from preparation.");

        public ValueTask<LevelFeatureMutation> PrepareWithOwnershipAsync(
            LevelEntityDesc desc,
            IContentManager? content,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(new LevelFeatureMutation(entity =>
            {
                Interlocked.Increment(ref _pinCount);
                entity.Set(new HealthComponent { MaxHealth = 1 });
                return () => Interlocked.Decrement(ref _pinCount);
            }));
        }
    }

    private static async Task<T> CommitWithFrameAsync<T>(EntityWorld world, Task<T> pending)
    {
        await world.WaitForCommandAsync().WaitAsync(TimeSpan.FromSeconds(5));
        world.BeginFrame(1f / 60f);
        world.EndFrame(1f / 60f);
        return await pending.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private sealed class RecordingPersistence : ILevelCellPersistence
    {
        public List<LevelCellCoord> LoadedCells { get; } = [];
        public List<LevelCellCoord> UnloadingCells { get; } = [];
        public List<int> UnloadingAliveEntityCounts { get; } = [];

        public void OnCellLoaded(LevelCellCoord coord, LevelInstance instance, EntityWorld world)
        {
            LoadedCells.Add(coord);
        }

        public void OnCellUnloading(LevelCellCoord coord, LevelInstance instance, EntityWorld world)
        {
            UnloadingCells.Add(coord);
            int alive = 0;
            foreach (KeyValuePair<string, EntityId> kvp in instance.Entities)
            {
                if (world.IsAlive(kvp.Value))
                {
                    alive++;
                }
            }

            UnloadingAliveEntityCounts.Add(alive);
        }
    }

    [Fact]
    public void PrefabSerializer_AndPrefabCooker_RoundTripDiffableJsonAndCookedBinary()
    {
        var prefab = new PrefabDocument
        {
            Version = 1,
            Name = "WatchTower",
            BasePrefabUri = "prefabs/base_tower.aibouprefab.json",
            Entities =
            [
                new LevelEntityDesc
                {
                    Id = "root",
                    Name = "TowerRoot",
                    Transform = new LevelTransformDesc
                    {
                        Position = new Vector3(1f, 2f, 3f),
                        Rotation = Quaternion.Identity,
                        Scale = new Vector3(1f, 2f, 1f)
                    },
                    Model = "models/tower.glb",
                    Components = [LevelComponentDesc.Create("Health", new HealthComponent { MaxHealth = 250 })]
                }
            ],
            Connections =
            [
                new LevelConnectionDesc
                {
                    From = "root",
                    Output = "OnDamaged",
                    To = "root",
                    Input = "Flash",
                    Delay = 0.25f
                }
            ],
            Overrides =
            [
                new PrefabPropertyOverride
                {
                    EntityId = "banner",
                    Model = "models/banner_red.glb",
                    Transform = new LevelTransformDesc { Position = new Vector3(0f, 5f, 0f) }
                },
                new PrefabPropertyOverride
                {
                    EntityId = "old_torch",
                    Removed = true
                }
            ]
        };

        string json = PrefabSerializer.SerializeJson(prefab);
        Assert.Contains("\"basePrefabUri\": \"prefabs/base_tower.aibouprefab.json\"", json, StringComparison.Ordinal);
        Assert.Contains("\"removed\": true", json, StringComparison.Ordinal);

        PrefabDocument fromJson = PrefabSerializer.DeserializeJson(json);
        Assert.Equal(1, fromJson.Version);
        Assert.Equal("WatchTower", fromJson.Name);
        Assert.Equal("prefabs/base_tower.aibouprefab.json", fromJson.BasePrefabUri);
        Assert.Single(fromJson.Entities);
        Assert.Equal(new Vector3(1f, 2f, 3f), fromJson.Entities[0].Transform!.Position);
        Assert.Equal(2, fromJson.Overrides!.Length);
        Assert.True(fromJson.Overrides[1].Removed);

        // Cooker path mapping and in-memory cooking to binary MemoryPack
        var cooker = new PrefabCooker();
        Assert.True(cooker.CanCook("prefabs/watch_tower.aibouprefab.json"));
        Assert.False(cooker.CanCook("levels/level1.aiboulvl.json"));
        Assert.Equal("prefabs/watch_tower.aibouprefab", cooker.GetCookedRelativePath("prefabs/watch_tower.aibouprefab.json"));

        byte[] utf8Json = PrefabSerializer.SerializeJsonUtf8(prefab);
        byte[] cookedBytes = PrefabCooker.CookBytes(utf8Json);
        Assert.True(cookedBytes.Length > 0);

        PrefabDocument fromCooked = PrefabSerializer.Deserialize(cookedBytes);
        Assert.Equal("WatchTower", fromCooked.Name);
        Assert.Equal(prefab.BasePrefabUri, fromCooked.BasePrefabUri);
        Assert.Equal(2, fromCooked.Overrides!.Length);
        Assert.Equal("models/banner_red.glb", fromCooked.Overrides[0].Model);
        Assert.True(fromCooked.Overrides[1].Removed);
    }

    [Fact]
    public async Task PrefabResolver_VariantInheritance_AppliesOverridesRemovalsCycleCheckAndPrefixedSpawning()
    {
        var provider = new MemoryContentProvider();

        var basePrefab = new PrefabDocument
        {
            Version = 1,
            Name = "BaseTurret",
            Entities =
            [
                new LevelEntityDesc
                {
                    Id = "base",
                    Transform = new LevelTransformDesc { Position = new Vector3(0f, 1f, 0f) },
                    Model = "models/turret_base.glb",
                    Components = [LevelComponentDesc.Create("Health", new HealthComponent { MaxHealth = 100 })]
                },
                new LevelEntityDesc
                {
                    Id = "barrel",
                    Parent = "base",
                    Transform = new LevelTransformDesc { Position = new Vector3(0f, 2f, 0f) },
                    Model = "models/barrel_std.glb"
                },
                new LevelEntityDesc
                {
                    Id = "shield",
                    Parent = "base",
                    Transform = new LevelTransformDesc { Position = new Vector3(0f, 0f, 1f) }
                },
                new LevelEntityDesc
                {
                    Id = "shield_trim",
                    Parent = "shield",
                    Transform = new LevelTransformDesc { Position = new Vector3(0f, 0.5f, 0f) }
                }
            ],
            Connections =
            [
                new LevelConnectionDesc { From = "base", Output = "OnFire", To = "barrel", Input = "Recoil" },
                new LevelConnectionDesc { From = "shield", Output = "OnBreak", To = "base", Input = "Alert" }
            ]
        };

        var eliteVariant = new PrefabDocument
        {
            Version = 1,
            Name = "EliteTurret",
            BasePrefabUri = "prefabs/base_turret.aibouprefab.json",
            Entities =
            [
                new LevelEntityDesc
                {
                    Id = "beacon",
                    Parent = "base",
                    Transform = new LevelTransformDesc { Position = new Vector3(0f, 3f, 0f) }
                }
            ],
            Overrides =
            [
                new PrefabPropertyOverride
                {
                    EntityId = "base",
                    Components = [LevelComponentDesc.Create("Health", new HealthComponent { MaxHealth = 500 })]
                },
                new PrefabPropertyOverride
                {
                    EntityId = "barrel",
                    Model = "models/barrel_plasma.glb",
                    Transform = new LevelTransformDesc { Position = new Vector3(0f, 2.5f, 0.5f) }
                },
                new PrefabPropertyOverride
                {
                    EntityId = "shield",
                    Removed = true
                }
            ]
        };

        provider.Add("prefabs/base_turret.aibouprefab.json", PrefabSerializer.SerializeJsonUtf8(basePrefab));
        provider.Add("prefabs/elite_turret.aibouprefab.json", PrefabSerializer.SerializeJsonUtf8(eliteVariant));

        // Cycle pair: A -> B -> A
        provider.Add("prefabs/cycle_a.aibouprefab.json", PrefabSerializer.SerializeJsonUtf8(new PrefabDocument
        {
            Name = "CycleA",
            BasePrefabUri = "prefabs/cycle_b.aibouprefab.json"
        }));
        provider.Add("prefabs/cycle_b.aibouprefab.json", PrefabSerializer.SerializeJsonUtf8(new PrefabDocument
        {
            Name = "CycleB",
            BasePrefabUri = "prefabs/cycle_a.aibouprefab.json"
        }));

        var modelFeature = new RecordingModelFeature();
        var loader = new LevelLoader(provider)
            .RegisterComponentFactory(new HealthComponentFactory())
            .UseFeature(modelFeature);
        var resolver = new PrefabResolver(provider, loader);

        // Verify cycle detection
        await Assert.ThrowsAsync<InvalidDataException>(() => resolver.ResolveAsync("prefabs/cycle_a.aibouprefab.json"));

        // Verify flattened document resolution
        LevelDocument resolved = await resolver.ResolveAsync("prefabs/elite_turret.aibouprefab.json");
        Assert.Equal("EliteTurret", resolved.Name);
        Assert.Equal(3, resolved.Entities.Length); // base, barrel, beacon (shield + shield_trim removed)
        Assert.DoesNotContain(resolved.Entities, e => e.Id is "shield" or "shield_trim");
        Assert.Single(resolved.Connections); // shield -> base connection stripped

        // Spawn two prefixed instances with distinct root transforms into the same EntityWorld
        using var world = new EntityWorld(maxEntities: 64);
        LevelInstance instA = await resolver.SpawnPrefabAsync(
            world,
            "prefabs/elite_turret.aibouprefab.json",
            rootTransform: new Transform(new Vector3(10f, 0f, 0f), Quaternion.Identity, Vector3.One),
            idPrefix: "t1/").WaitAsync(TimeSpan.FromSeconds(10));
        LevelInstance instB = await CommitWithFrameAsync(world, resolver.SpawnPrefabQueuedAsync(
            world,
            "prefabs/elite_turret.aibouprefab.json",
            rootTransform: new Transform(new Vector3(-20f, 0f, 5f), Quaternion.Identity, Vector3.One),
            idPrefix: "t2/"));

        EntityId baseA = instA.GetEntity("t1/base");
        EntityId barrelA = instA.GetEntity("t1/barrel");
        EntityId baseB = instB.GetEntity("t2/base");
        Assert.NotEqual(baseA, baseB);

        // Root transform applied to root entity ("base" had local Y=1)
        Assert.Equal(new Vector3(10f, 1f, 0f), world.Transforms.GetPositionRef(baseA.SlotIndex));
        Assert.Equal(new Vector3(-20f, 1f, 5f), world.Transforms.GetPositionRef(baseB.SlotIndex));

        // Child transform preserved relative to parent & overridden model applied
        Assert.Equal(new Vector3(0f, 2.5f, 0.5f), world.Transforms.GetPositionRef(barrelA.SlotIndex));
        Assert.Equal("models/barrel_plasma.glb", modelFeature.AppliedModels[barrelA]);

        // Overridden Health component applied
        Assert.Equal(500, world.Table<HealthComponent>().GetRef(baseA).MaxHealth);
        Assert.Equal(500, world.Table<HealthComponent>().GetRef(baseB).MaxHealth);
        Assert.Equal(1, instA.ConnectionCount);
        Assert.Equal(1, instB.ConnectionCount);
    }

    [Fact]
    public async Task LevelStreamer_HysteresisLoadUnloadAndPersistence_WorksCleanly()
    {
        var provider = new MemoryContentProvider();
        provider.Add("cells/0_0.aiboulvl", LevelLoader.Serialize(new LevelDocument
        {
            Name = "Cell_0_0",
            Entities =
            [
                new LevelEntityDesc
                {
                    Id = "origin_rock",
                    Transform = new LevelTransformDesc { Position = new Vector3(1f, 0f, 2f) }
                }
            ]
        }));
        provider.Add("cells/1_0.aiboulvl", LevelLoader.Serialize(new LevelDocument
        {
            Name = "Cell_1_0",
            Entities =
            [
                new LevelEntityDesc
                {
                    Id = "east_tree",
                    Transform = new LevelTransformDesc { Position = new Vector3(5f, 0f, 0f) }
                }
            ]
        }));

        var manifest = new LevelStreamingManifest
        {
            CellSize = 256f,
            LoadRadius = 200f,
            UnloadRadius = 300f,
            Cells =
            [
                new LevelCellDescriptor { Coord = new LevelCellCoord(0, 0), LevelUri = "cells/0_0.aiboulvl", WorldOffset = Vector3.Zero },
                new LevelCellDescriptor { Coord = new LevelCellCoord(1, 0), LevelUri = "cells/1_0.aiboulvl", WorldOffset = new Vector3(256f, 0f, 0f) }
            ]
        };

        // Verify manifest diffable JSON round-trip
        string manifestJson = LevelStreamingManifest.SerializeJson(manifest);
        LevelStreamingManifest roundTripped = LevelStreamingManifest.DeserializeJson(manifestJson);
        Assert.Equal(256f, roundTripped.CellSize);
        Assert.Equal(200f, roundTripped.LoadRadius);
        Assert.Equal(300f, roundTripped.UnloadRadius);
        Assert.Equal(2, roundTripped.Cells.Length);
        Assert.Equal("1,0", roundTripped.Cells[1].Coord.ToKey());

        using var world = new EntityWorld(maxEntities: 64);
        var loader = new LevelLoader(provider);
        var persistence = new RecordingPersistence();
        using var streamer = new LevelStreamer(world, loader, roundTripped, persistence);

        // 1. Focal at (0,0,0): cell (0,0) is at distance 0 (<= 200 => loads); cell (1,0) is at distance 256 (> 200 => stays unloaded)
        streamer.Update(Vector3.Zero);
        await streamer.FlushPendingLoadsAsync();

        Assert.Equal(LevelCellState.Loaded, streamer.GetCellState(new LevelCellCoord(0, 0)));
        Assert.Equal(LevelCellState.Unloaded, streamer.GetCellState(new LevelCellCoord(1, 0)));
        Assert.Equal(["cells/0_0.aiboulvl"], provider.PrefetchedLevels);
        Assert.Equal(1, streamer.LoadedCellCount);
        Assert.Equal(0, streamer.LoadingCellCount);
        Assert.Single(persistence.LoadedCells);
        Assert.True(streamer.TryGetLoadedInstance(new LevelCellCoord(0, 0), out LevelInstance? cell00));
        EntityId rockId = cell00.GetEntity("origin_rock");
        Assert.True(world.IsAlive(rockId));

        // 2. Move focal to X=250: cell (0,0) is at dist 250 (between LoadRadius 200 and UnloadRadius 300 => hysteresis keeps it Loaded!)
        //    cell (1,0) is at dist 6 (<= 200 => loads!)
        streamer.Update(new Vector3(250f, 0f, 0f));
        await streamer.FlushPendingLoadsAsync();

        Assert.Equal(LevelCellState.Loaded, streamer.GetCellState(new LevelCellCoord(0, 0)));
        Assert.Equal(LevelCellState.Loaded, streamer.GetCellState(new LevelCellCoord(1, 0)));
        Assert.Equal(["cells/0_0.aiboulvl", "cells/1_0.aiboulvl"], provider.PrefetchedLevels);
        Assert.Equal(2, streamer.LoadedCellCount);
        Assert.True(streamer.TryGetLoadedInstance(new LevelCellCoord(1, 0), out LevelInstance? cell10));
        EntityId treeId = cell10.GetEntity("east_tree");
        Assert.Equal(new Vector3(261f, 0f, 0f), world.Transforms.GetPositionRef(treeId.SlotIndex));

        // 3. Move focal to X=350: unload is committed now; entity reclamation is deferred to frame retirement.
        streamer.Update(new Vector3(350f, 0f, 0f));
        await streamer.FlushPendingLoadsAsync();

        Assert.Equal(LevelCellState.Unloaded, streamer.GetCellState(new LevelCellCoord(0, 0)));
        Assert.Equal(LevelCellState.Loaded, streamer.GetCellState(new LevelCellCoord(1, 0)));
        Assert.Equal(["cells/0_0.aiboulvl"], provider.ReleasedLevels);
        Assert.Equal(1, streamer.LoadedCellCount);
        Assert.True(world.IsAlive(rockId));
        world.BeginFrame(1f / 60f);
        world.EndFrame(1f / 60f);
        Assert.False(world.IsAlive(rockId));
        Assert.True(world.IsAlive(treeId));
        Assert.Single(persistence.UnloadingCells);
        Assert.Equal(new LevelCellCoord(0, 0), persistence.UnloadingCells[0]);
        Assert.Equal(1, persistence.UnloadingAliveEntityCounts[0]);
    }

    [Fact]
    public async Task LevelStreamer_FloatingOriginShift_KeepsCellDistancesAndSpawnOffsetsExact()
    {
        var provider = new MemoryContentProvider();
        provider.Add("cells/near.aiboulvl", LevelLoader.Serialize(new LevelDocument
        {
            Name = "Near",
            Entities = [new LevelEntityDesc { Id = "near_marker", Transform = new LevelTransformDesc { Position = Vector3.Zero } }]
        }));
        provider.Add("cells/far.aiboulvl", LevelLoader.Serialize(new LevelDocument
        {
            Name = "Far",
            Entities = [new LevelEntityDesc { Id = "far_marker", Transform = new LevelTransformDesc { Position = new Vector3(4f, 0f, 0f) } }]
        }));

        var manifest = new LevelStreamingManifest
        {
            CellSize = 256f,
            LoadRadius = 300f,
            UnloadRadius = 400f,
            Cells =
            [
                new LevelCellDescriptor { Coord = new LevelCellCoord(0, 0), LevelUri = "cells/near.aiboulvl", WorldOffset = Vector3.Zero },
                new LevelCellDescriptor { Coord = new LevelCellCoord(10, 0), LevelUri = "cells/far.aiboulvl", WorldOffset = new Vector3(2560f, 0f, 0f) }
            ]
        };

        using var world = new EntityWorld(maxEntities: 64);
        var loader = new LevelLoader(provider);
        using var streamer = new LevelStreamer(world, loader, manifest);
        var originController = new WorldOriginController(shiftThreshold: 2000f);
        originController.RegisterListener(world);
        originController.RegisterListener(streamer);

        // Start near origin: (0,0) loads, (10,0) stays unloaded
        streamer.Update(Vector3.Zero);
        await streamer.FlushPendingLoadsAsync();
        Assert.Equal(LevelCellState.Loaded, streamer.GetCellState(new LevelCellCoord(0, 0)));
        Assert.Equal(LevelCellState.Unloaded, streamer.GetCellState(new LevelCellCoord(10, 0)));

        // Travel to local X = 2500 -> triggers Floating Origin shift! Local focal becomes (0,0,0), CurrentOrigin.X == 2500
        Vector3 focalLocal = new(2500f, 0f, 0f);
        bool shifted = originController.TryRecenter(focalLocal, out Vector3 delta);
        Assert.True(shifted);
        focalLocal += delta;
        Assert.Equal(Vector3.Zero, focalLocal);
        Assert.Equal(2500.0, streamer.CurrentOrigin.X, precision: 6);

        // Update with recentered local focal (0,0,0):
        // Cell (0,0) is now at local X = -2500 (> UnloadRadius 400 => unloads)
        // Cell (10,0) is now at local X = +60 (<= LoadRadius 300 => loads, and its entity spawns at local X = 60 + 4 = 64!)
        streamer.Update(focalLocal);
        await streamer.FlushPendingLoadsAsync();

        Assert.Equal(LevelCellState.Unloaded, streamer.GetCellState(new LevelCellCoord(0, 0)));
        Assert.Equal(LevelCellState.Loaded, streamer.GetCellState(new LevelCellCoord(10, 0)));
        Assert.True(streamer.TryGetLoadedInstance(new LevelCellCoord(10, 0), out LevelInstance? farInstance));
        EntityId farMarker = farInstance.GetEntity("far_marker");
        Assert.Equal(new Vector3(64f, 0f, 0f), world.Transforms.GetPositionRef(farMarker.SlotIndex));
    }

    [Fact]
    public async Task LevelStreamer_SteadyStateUpdate_AllocatesZeroBytes()
    {
        var provider = new MemoryContentProvider();
        provider.Add("cells/0_0.aiboulvl", LevelLoader.Serialize(new LevelDocument
        {
            Name = "Cell_0_0",
            Entities = [new LevelEntityDesc { Id = "e0" }]
        }));
        provider.Add("cells/2_0.aiboulvl", LevelLoader.Serialize(new LevelDocument
        {
            Name = "Cell_2_0",
            Entities = [new LevelEntityDesc { Id = "e1" }]
        }));

        var manifest = new LevelStreamingManifest
        {
            CellSize = 256f,
            LoadRadius = 200f,
            UnloadRadius = 300f,
            Cells =
            [
                new LevelCellDescriptor { Coord = new LevelCellCoord(0, 0), LevelUri = "cells/0_0.aiboulvl", WorldOffset = Vector3.Zero },
                new LevelCellDescriptor { Coord = new LevelCellCoord(2, 0), LevelUri = "cells/2_0.aiboulvl", WorldOffset = new Vector3(512f, 0f, 0f) }
            ]
        };

        using var world = new EntityWorld(maxEntities: 64);
        var loader = new LevelLoader(provider);
        using var streamer = new LevelStreamer(world, loader, manifest);

        // Prime initial cell load so steady-state Update has no transitions
        streamer.Update(Vector3.Zero);
        await streamer.FlushPendingLoadsAsync();
        Assert.Equal(LevelCellState.Loaded, streamer.GetCellState(new LevelCellCoord(0, 0)));

        var focal = new Vector3(10f, 0f, 5f);
        AllocationGate.AssertZeroAllocation(() =>
        {
            streamer.Update(focal);
        });
    }

    [Fact]
    public async Task LevelStreamer_FrameBoundaryCommitsWithoutExplicitFlush()
    {
        var provider = new MemoryContentProvider();
        provider.Add("cells/frame.aiboulvl", LevelLoader.Serialize(new LevelDocument
        {
            Name = "Frame",
            Entities = [new LevelEntityDesc { Id = "frame_entity" }]
        }));

        using var world = new EntityWorld(maxEntities: 16);
        using var streamer = new LevelStreamer(world, new LevelLoader(provider), new LevelStreamingManifest
        {
            CellSize = 1f,
            LoadRadius = 10f,
            UnloadRadius = 20f,
            Cells = [new LevelCellDescriptor
            {
                Coord = new LevelCellCoord(0, 0),
                LevelUri = "cells/frame.aiboulvl"
            }]
        });

        streamer.Update(Vector3.Zero);
        Assert.Equal(LevelCellState.Loading, streamer.GetCellState(new LevelCellCoord(0, 0)));

        await world.WaitForCommandAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, world.EntityCount);
        streamer.Update(new Vector3(100, 0, 0));
        await streamer.FlushPendingLoadsAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, world.EntityCount);
        Assert.Equal(0, streamer.LoadingCellCount);

        streamer.Update(Vector3.Zero);
        await world.WaitForCommandAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, world.EntityCount);
        world.BeginFrame(1f / 60f);
        world.EndFrame(1f / 60f);

        Assert.Equal(LevelCellState.Loaded, streamer.GetCellState(new LevelCellCoord(0, 0)));
        Assert.Equal(1, streamer.LoadedCellCount);
    }

    [Fact]
    public async Task LevelLoader_PreparationValidatesSnapshotsAndCanBeReused()
    {
        var feature = new PreparedMarkerFeature();
        var loader = new LevelLoader(Array.Empty<IContentProvider>()).UseFeature(feature);
        var source = new LevelDocument
        {
            Name = "Prepared",
            Entities = [new LevelEntityDesc { Id = "original", Model = "prepared" }]
        };

        LevelLoadPreparation preparation = await loader.PrepareDocumentAsync(source);
        source.Name = "Changed";
        source.Entities[0].Id = "changed";

        using var firstWorld = new EntityWorld(maxEntities: 8);
        using var secondWorld = new EntityWorld(maxEntities: 8);
        LevelInstance first = loader.CommitPrepared(firstWorld, preparation);
        LevelInstance second = loader.CommitPrepared(secondWorld, preparation);

        Assert.Equal("Prepared", first.Name);
        Assert.True(first.TryGetEntity("original", out EntityId firstId));
        Assert.True(second.TryGetEntity("original", out EntityId secondId));
        Assert.True(firstWorld.IsAlive(firstId));
        Assert.True(secondWorld.IsAlive(secondId));
        Assert.Equal(1, feature.PrepareCount);
        var foreignLoader = new LevelLoader(Array.Empty<IContentProvider>());
        Assert.Throws<ArgumentException>(() => foreignLoader.CommitPrepared(firstWorld, preparation));

        await Assert.ThrowsAsync<InvalidDataException>(() => loader.PrepareDocumentAsync(new LevelDocument
        {
            Name = "Invalid",
            Entities = [new LevelEntityDesc { Id = "child", Parent = "missing" }]
        }));
    }

    [Fact]
    public async Task LevelLoader_CommitFailureRollsBackAtWorldRetirementBoundary()
    {
        var feature = new OwnedMarkerFeature();
        var loader = new LevelLoader(Array.Empty<IContentProvider>())
            .RegisterComponentFactory(new ThrowingComponentFactory())
            .UseFeature(feature);
        LevelLoadPreparation preparation = await loader.PrepareDocumentAsync(new LevelDocument
        {
            Name = "Rollback",
            Entities =
            [
                new LevelEntityDesc
                {
                    Id = "partial",
                    Model = "owned",
                    Components = [new LevelComponentDesc { Type = "Throw" }]
                }
            ]
        });
        using var world = new EntityWorld(maxEntities: 8);

        Assert.Throws<InvalidOperationException>(() => loader.CommitPrepared(world, preparation));
        Assert.Equal(0, feature.PinCount);
        Assert.Equal(1, world.EntityCount);

        world.BeginFrame(1f / 60f);
        world.EndFrame(1f / 60f);
        Assert.Equal(0, world.EntityCount);
    }

    [Fact]
    public async Task LevelLoader_ResourceMutationTransfersAndReleasesOnePinPerInstance()
    {
        var feature = new OwnedMarkerFeature();
        var loader = new LevelLoader(Array.Empty<IContentProvider>()).UseFeature(feature);
        LevelLoadPreparation preparation = await loader.PrepareDocumentAsync(new LevelDocument
        {
            Name = "Owned",
            Entities = [new LevelEntityDesc { Id = "owner", Model = "owned" }]
        });
        Assert.Equal(0, feature.PinCount);

        using var world = new EntityWorld(maxEntities: 8);
        LevelInstance instance = loader.CommitPrepared(world, preparation);
        Assert.Equal(1, feature.PinCount);
        LevelLoader.Retire(world, instance);
        LevelLoader.Retire(world, instance);
        Assert.Equal(0, feature.PinCount);

        LevelInstance resetInstance = loader.CommitPrepared(world, preparation);
        Assert.Equal(1, feature.PinCount);
        world.Reset();
        Assert.Equal(0, feature.PinCount);
        LevelLoader.Retire(world, resetInstance);
        Assert.Equal(0, feature.PinCount);
    }

    [Fact]
    public async Task LevelLoader_QueuedCommitCancellationAndResetDiscardDoNotMutateWorld()
    {
        var feature = new OwnedMarkerFeature();
        var loader = new LevelLoader(Array.Empty<IContentProvider>()).UseFeature(feature);
        LevelLoadPreparation preparation = await loader.PrepareDocumentAsync(new LevelDocument
        {
            Name = "Queued",
            Entities = [new LevelEntityDesc { Id = "queued", Model = "owned" }]
        });
        Assert.Equal(0, feature.PinCount);

        using var cancelledWorld = new EntityWorld(maxEntities: 8);
        using var cancellation = new CancellationTokenSource();
        Task<LevelInstance> cancelled = loader.CommitQueuedAsync(cancelledWorld, preparation, cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await cancelled);
        cancelledWorld.CommitCommands();
        Assert.Equal(0, cancelledWorld.EntityCount);

        using var resetWorld = new EntityWorld(maxEntities: 8);
        Task<LevelInstance> discarded = loader.CommitQueuedAsync(resetWorld, preparation);
        await resetWorld.WaitForCommandAsync().WaitAsync(TimeSpan.FromSeconds(5));
        resetWorld.Reset();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await discarded);
        Assert.Equal(0, resetWorld.EntityCount);
        Assert.Equal(0, feature.PinCount);

        using var committedWorld = new EntityWorld(maxEntities: 8);
        LevelInstance committed = await CommitWithFrameAsync(committedWorld, loader.CommitQueuedAsync(committedWorld, preparation));
        Assert.Equal(1, feature.PinCount);
        LevelLoader.Retire(committedWorld, committed);
        Assert.Equal(0, feature.PinCount);
    }

    [Fact]
    public async Task LevelLoader_QueuedCommitEnqueueFailureFaultsBeforeMutation()
    {
        var loader = new LevelLoader(Array.Empty<IContentProvider>());
        LevelLoadPreparation preparation = await loader.PrepareDocumentAsync(new LevelDocument
        {
            Name = "UnavailableWorld",
            Entities = [new LevelEntityDesc { Id = "never_spawned" }]
        });
        var world = new EntityWorld(maxEntities: 8);
        world.Dispose();

        Task<LevelInstance> pending = loader.CommitQueuedAsync(world, preparation);
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await pending);
    }

    [Fact]
    public async Task LevelStreamer_ResetDiscardAndWorldResetDoNotLeaveStaleCells()
    {
        var provider = new MemoryContentProvider();
        provider.Add("cells/reset.aiboulvl", LevelLoader.Serialize(new LevelDocument
        {
            Name = "Reset",
            Entities = [new LevelEntityDesc { Id = "cell_entity", Model = "owned" }]
        }));
        var manifest = new LevelStreamingManifest
        {
            CellSize = 1f,
            LoadRadius = 2f,
            UnloadRadius = 4f,
            Cells = [new LevelCellDescriptor { Coord = new LevelCellCoord(0, 0), LevelUri = "cells/reset.aiboulvl" }]
        };
        var feature = new OwnedMarkerFeature();
        var loader = new LevelLoader(provider).UseFeature(feature);

        var resetWorld = new EntityWorld(maxEntities: 8);
        var resetStreamer = new LevelStreamer(resetWorld, loader, manifest);
        resetStreamer.Update(Vector3.Zero);
        await resetStreamer.FlushPendingLoadsAsync();
        Assert.Equal(1, feature.PinCount);
        resetStreamer.Update(new Vector3(10f, 0f, 0f));
        Assert.Equal(LevelCellState.Unloading, resetStreamer.GetCellState(new LevelCellCoord(0, 0)));
        resetWorld.Reset();
        Assert.Equal(LevelCellState.Unloaded, resetStreamer.GetCellState(new LevelCellCoord(0, 0)));
        Assert.Equal(0, resetStreamer.LoadedCellCount);
        Assert.Equal(0, feature.PinCount);
        await resetStreamer.FlushPendingLoadsAsync();
        resetStreamer.Dispose();
        resetWorld.Dispose();

        var resetLoadedWorld = new EntityWorld(maxEntities: 8);
        var resetLoadedStreamer = new LevelStreamer(resetLoadedWorld, loader, manifest);
        resetLoadedStreamer.Update(Vector3.Zero);
        await resetLoadedStreamer.FlushPendingLoadsAsync();
        Assert.Equal(1, feature.PinCount);
        resetLoadedWorld.Dispose();
        Assert.Equal(LevelCellState.Unloaded, resetLoadedStreamer.GetCellState(new LevelCellCoord(0, 0)));
        Assert.Equal(0, resetLoadedStreamer.LoadedCellCount);
        Assert.Equal(0, feature.PinCount);
        resetLoadedStreamer.Dispose();
    }

    [Fact]
    public async Task LevelStreamer_SlowLoadsOverlapAndMovementDoesNotBlockWorldOrLoseCells()
    {
        byte[] bytes = LevelLoader.Serialize(new LevelDocument
        {
            Name = "SlowCell",
            Entities = [new LevelEntityDesc { Id = "marker" }]
        });
        var provider = new SlowMemoryContentProvider(bytes, expectedOpenCount: 2);
        using var world = new EntityWorld(maxEntities: 16);
        using var streamer = new LevelStreamer(world, new LevelLoader(provider), new LevelStreamingManifest
        {
            CellSize = 1f,
            LoadRadius = 2f,
            UnloadRadius = 4f,
            Cells =
            [
                new LevelCellDescriptor { Coord = new LevelCellCoord(0, 0), LevelUri = "cells/first.aiboulvl" },
                new LevelCellDescriptor { Coord = new LevelCellCoord(1, 0), LevelUri = "cells/second.aiboulvl", WorldOffset = Vector3.One }
            ]
        });

        streamer.Update(Vector3.Zero);
        await provider.WaitForOpenCountAsync();
        Assert.Equal(2, streamer.LoadingCellCount);

        world.BeginFrame(1f / 60f);
        world.EndFrame(1f / 60f);
        Assert.Equal(0, world.EntityCount);

        streamer.Update(new Vector3(20f, 0f, 0f));
        streamer.Update(Vector3.Zero);
        provider.Release();
        await streamer.FlushPendingLoadsAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, streamer.LoadedCellCount);
        Assert.Equal(0, streamer.LoadingCellCount);
        streamer.Update(new Vector3(20f, 0f, 0f));
        await streamer.FlushPendingLoadsAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, world.EntityCount);

        world.BeginFrame(1f / 60f);
        world.EndFrame(1f / 60f);
        Assert.Equal(0, world.EntityCount);
        Assert.Equal(0, streamer.LoadedCellCount);
    }

    [Fact]
    public async Task LevelStreamer_DisposeCancelsSlowPreparationAndResetsLoadingState()
    {
        byte[] bytes = LevelLoader.Serialize(new LevelDocument
        {
            Name = "CancelledCell",
            Entities = [new LevelEntityDesc { Id = "marker" }]
        });
        var provider = new SlowMemoryContentProvider(bytes, expectedOpenCount: 1);
        using var world = new EntityWorld(maxEntities: 8);
        var streamer = new LevelStreamer(world, new LevelLoader(provider), new LevelStreamingManifest
        {
            CellSize = 1f,
            LoadRadius = 2f,
            UnloadRadius = 4f,
            Cells = [new LevelCellDescriptor { Coord = new LevelCellCoord(0, 0), LevelUri = "cells/cancel.aiboulvl" }]
        });

        streamer.Update(Vector3.Zero);
        await provider.WaitForOpenCountAsync();
        streamer.Dispose();

        var timeout = Stopwatch.StartNew();
        while (streamer.LoadingCellCount != 0 && timeout.Elapsed < TimeSpan.FromSeconds(5))
        {
            await Task.Delay(10);
        }

        Assert.Equal(0, streamer.LoadingCellCount);
        Assert.Equal(LevelCellState.Unloaded, streamer.GetCellState(new LevelCellCoord(0, 0)));
        Assert.Equal(0, world.EntityCount);
    }
}
