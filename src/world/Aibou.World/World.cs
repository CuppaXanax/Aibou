using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Jobs;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.World.Components;
using Aibou.World.Systems;

namespace Aibou.World;

/// <summary>
/// Manages entity lifetimes, spatial hierarchies, typed unmanaged component tables, optional <see cref="Actor"/> scripts, and deterministic simulation tick phases.
/// Each frame executes in order: <see cref="TickPhase.PrePhysics"/>, fixed-timestep <see cref="TickPhase.FixedPhysics"/>, <see cref="TickPhase.PostPhysics"/>, world-matrix propagation, <see cref="TickPhase.RenderSync"/>, and deferred entity destruction.
/// </summary>
public sealed class World : IEngineSubsystem
{
    private readonly int _maxEntities;
    private readonly Dictionary<Type, IComponentTable> _tables = new();
    private readonly List<IComponentTable> _tableList = [];
    private readonly List<IWorldSystem> _prePhysicsSystems = [];
    private readonly List<IWorldSystem> _fixedPhysicsSystems = [];
    private readonly List<IWorldSystem> _postPhysicsSystems = [];
    private readonly List<IWorldSystem> _renderSyncSystems = [];

    private IWorldSystem[][] _prePhysicsWaves = [];
    private IWorldSystem[][] _fixedPhysicsWaves = [];
    private IWorldSystem[][] _postPhysicsWaves = [];
    private IWorldSystem[][] _renderSyncWaves = [];
    private bool _wavesDirty = true;

    private IWorldSystem[]? _activeWave;
    private float _activeWaveDt;
    private readonly JobRangeDelegate _waveRunner;
    private JobScheduler? _jobScheduler;

    private readonly List<Actor> _actors = [];
    private readonly Dictionary<int, Actor> _entityActors = new();
    private readonly List<EntityId> _pendingDespawn = [];
    private readonly Dictionary<int, string> _names = new();

    private float _fixedAccumulator;

    public string Name => "Aibou.World";
    public int ExecutionOrder => -20;

    public TransformStorage Transforms { get; }
    public IAibouServiceProvider Services { get; private set; } = null!;
    internal RendererSubsystem? Renderer { get; private set; }
    internal IAnimationSystem? Animation { get; private set; }

    public float FixedTimestep { get; set; } = 1.0f / 60.0f;
    public float TimeScale { get; set; } = 1.0f;
    public bool IsPaused { get; set; }
    public int EntityCount => Transforms.ActiveCount;

    public World(int maxEntities = 131072)
    {
        _maxEntities = maxEntities;
        Transforms = new TransformStorage(maxEntities);
        _waveRunner = ExecuteWaveRange;
    }

    public void Initialize(IAibouServiceProvider services)
    {
        Services = services;
        Renderer = services.GetService<RendererSubsystem>();
        Animation = services.GetService<IAnimationSystem>();
        _jobScheduler = services.GetService<JobScheduler>();

        if (Renderer is not null)
        {
            AddSystem(new RenderSyncSystem());
        }
    }

    public Entity Spawn(string? name = null, Transform? initialTransform = null)
    {
        EntityId id = Transforms.Allocate(initialTransform ?? Transform.Identity);
        if (!string.IsNullOrEmpty(name))
        {
            _names[id.SlotIndex] = name;
        }
        return new Entity(this, id);
    }

    public TActor SpawnActor<TActor>(string? name = null, Transform? initialTransform = null) where TActor : Actor, new()
    {
        Entity entity = Spawn(name ?? typeof(TActor).Name, initialTransform);
        var actor = new TActor { Entity = entity, Name = name ?? typeof(TActor).Name };
        _actors.Add(actor);
        _entityActors[entity.Id.SlotIndex] = actor;
        actor.OnSpawn();
        return actor;
    }

    public Actor SpawnActor(string? name = null, Transform? initialTransform = null)
    {
        Entity entity = Spawn(name ?? "Actor", initialTransform);
        var actor = new Actor { Entity = entity, Name = name ?? "Actor" };
        _actors.Add(actor);
        _entityActors[entity.Id.SlotIndex] = actor;
        actor.OnSpawn();
        return actor;
    }

    /// <summary>
    /// Creates an animation instance for the specified model's skeleton and attaches its <see cref="AnimatorData"/> to the entity.
    /// </summary>
    public bool BindModelAnimation(Entity entity, AssetHandle<AibouModel> modelHandle, int morphTargetCount = 3)
    {
        if (Animation is null) return false;
        var content = Services.GetRequiredService<IContentManager>();
        if (!content.TryGetModel(modelHandle, out var model) || model is null || !model.Skeleton.IsValid)
            return false;

        var defHandle = Animation.CreateInstance(model.Skeleton, morphTargetCount);
        if (model.Animations.Length > 0)
        {
            Animation.PlayClip(defHandle, model.Animations[0], loop: true);
        }
        entity.Set(new AnimatorData(defHandle));
        return true;
    }

    public bool IsAlive(EntityId id) => Transforms.IsValid(id);

    public string GetName(EntityId id) =>
        _names.TryGetValue(id.SlotIndex, out var name) ? name : string.Empty;

    public ComponentTable<T> Table<T>() where T : unmanaged
    {
        Type key = typeof(T);
        if (_tables.TryGetValue(key, out var existing))
            return (ComponentTable<T>)existing;

        var table = new ComponentTable<T>(_maxEntities);
        _tables[key] = table;
        _tableList.Add(table);
        return table;
    }

    public void AddSystem(IWorldSystem system)
    {
        switch (system.Phase)
        {
            case TickPhase.PrePhysics: _prePhysicsSystems.Add(system); break;
            case TickPhase.FixedPhysics: _fixedPhysicsSystems.Add(system); break;
            case TickPhase.PostPhysics: _postPhysicsSystems.Add(system); break;
            case TickPhase.RenderSync: _renderSyncSystems.Add(system); break;
        }
        _wavesDirty = true;
    }

    public void Despawn(EntityId id)
    {
        if (!IsAlive(id)) return;
        _pendingDespawn.Add(id);
    }

    public void Tick(FrameContext context)
    {
        if (_wavesDirty)
        {
            _prePhysicsWaves = SystemWavePlanner.BuildWaves(_prePhysicsSystems);
            _fixedPhysicsWaves = SystemWavePlanner.BuildWaves(_fixedPhysicsSystems);
            _postPhysicsWaves = SystemWavePlanner.BuildWaves(_postPhysicsSystems);
            _renderSyncWaves = SystemWavePlanner.BuildWaves(_renderSyncSystems);
            _wavesDirty = false;
        }

        float dt = IsPaused ? 0f : (float)context.DeltaTimeSeconds * TimeScale;

        RunWaves(_prePhysicsWaves, dt);
        for (int i = 0; i < _actors.Count; i++)
        {
            _actors[i].OnTick(dt);
        }

        if (dt > 0f && _fixedPhysicsWaves.Length > 0 && FixedTimestep > 0f)
        {
            _fixedAccumulator = System.Math.Min(_fixedAccumulator + dt, FixedTimestep * 4f);
            while (_fixedAccumulator >= FixedTimestep)
            {
                RunWaves(_fixedPhysicsWaves, FixedTimestep);
                _fixedAccumulator -= FixedTimestep;
            }
        }

        RunWaves(_postPhysicsWaves, dt);
        Transforms.PropagateWorldMatrices();
        RunWaves(_renderSyncWaves, dt);
        FlushPendingDespawns();
    }

    private void RunWaves(IWorldSystem[][] waves, float dt)
    {
        for (int w = 0; w < waves.Length; w++)
        {
            var wave = waves[w];
            if (wave.Length == 1 || _jobScheduler is null)
            {
                for (int i = 0; i < wave.Length; i++)
                {
                    wave[i].Execute(this, dt);
                }
            }
            else
            {
                _activeWave = wave;
                _activeWaveDt = dt;
                _jobScheduler.DispatchParallelFor(wave.Length, batchSize: 1, _waveRunner, adaptiveInlineThreshold: 2);
                _activeWave = null;
            }
        }
    }

    private void ExecuteWaveRange(int startInclusive, int endExclusive, int _)
    {
        var wave = _activeWave;
        if (wave is null) return;
        float dt = _activeWaveDt;
        for (int i = startInclusive; i < endExclusive; i++)
        {
            wave[i].Execute(this, dt);
        }
    }

    private void FlushPendingDespawns()
    {
        if (_pendingDespawn.Count == 0) return;

        var animTable = Table<AnimatorData>();
        for (int i = 0; i < _pendingDespawn.Count; i++)
        {
            EntityId id = _pendingDespawn[i];
            if (!Transforms.IsValid(id)) continue;

            int slot = id.SlotIndex;
            if (_entityActors.Remove(slot, out var actor))
            {
                actor.OnDestroy();
                _actors.Remove(actor);
            }

            if (animTable.Has(id))
            {
                Animation?.DestroyInstance(animTable.GetRef(id).Handle);
            }

            for (int t = 0; t < _tableList.Count; t++)
            {
                _tableList[t].OnEntityDestroyed(slot);
            }

            _names.Remove(slot);
            Transforms.Free(id);
        }
        _pendingDespawn.Clear();
    }

    public void Shutdown()
    {
        for (int i = _actors.Count - 1; i >= 0; i--)
        {
            _actors[i].OnDestroy();
        }
        _actors.Clear();
        _entityActors.Clear();
        _pendingDespawn.Clear();
        _names.Clear();
        for (int t = 0; t < _tableList.Count; t++)
        {
            _tableList[t].Clear();
        }
    }

    public void Dispose() => Shutdown();
}
