using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Jobs;
using Aibou.Core.Math;
using Aibou.Core.Time;
using Aibou.Rendering;
using Aibou.World.Components;
using Aibou.World.Systems;

namespace Aibou.World;

/// <summary>
/// Manages entity lifetimes, spatial hierarchies, typed unmanaged component tables, gameplay signals, optional <see cref="Actor"/> scripts, and deterministic simulation tick phases.
/// Each frame executes in order: signal delivery, <see cref="TickPhase.PrePhysics"/>, fixed-timestep <see cref="TickPhase.FixedPhysics"/>, <see cref="TickPhase.PostPhysics"/>, world-matrix propagation, <see cref="TickPhase.RenderSync"/>, and deferred entity destruction.
/// </summary>
public sealed class EntityWorld : IEngineSubsystem
{
    private readonly int _maxEntities;
    private readonly TransformStorage? _transforms3D;
    private readonly Transform2DStorage? _transforms2D;
    private readonly ISpatialStorage[] _spatial;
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
    private SimulationClock _clock = new();

    private readonly List<Actor> _actors = [];
    private readonly Dictionary<int, Actor> _entityActors = new();
    private readonly List<EntityId> _pendingDespawn = [];
    private readonly Dictionary<int, string> _names = new();

    private bool _inTick;
    private bool _resetRequested;

    public string Name => "Aibou.World";
    public int ExecutionOrder => -20;

    public EntityRegistry Registry { get; }
    public WorldSpace Space { get; }
    public bool HasTransforms3D => _transforms3D is not null;
    public bool HasTransforms2D => _transforms2D is not null;

    public TransformStorage Transforms => _transforms3D
        ?? throw new InvalidOperationException("World created without Space3D; use Transforms2D / Transform2D component.");

    public Transform2DStorage Transforms2D => _transforms2D
        ?? throw new InvalidOperationException("World created without Space2D; use Transforms / Space3D.");

    public SignalBus Signals { get; } = new();
    public SimulationClock Clock => _clock;
    public IAibouServiceProvider Services { get; private set; } = null!;
    internal RendererSubsystem? Renderer { get; private set; }
    internal IAnimationSystem? Animation { get; private set; }

    /// <summary>
    /// Raised at the end of <see cref="Reset"/> so external subsystems (such as physics) can drain transient queues.
    /// </summary>
    public event Action? OnReset;

    public float FixedTimestep { get => _clock.FixedDeltaTime; set => _clock.FixedDeltaTime = value; }
    public float TimeScale { get => _clock.TimeScale; set => _clock.TimeScale = value; }
    public bool IsPaused { get => _clock.IsPaused; set => _clock.IsPaused = value; }
    public int EntityCount => Registry.ActiveCount;

    public EntityWorld(int maxEntities = 131072, WorldSpace space = WorldSpace.Space3D)
    {
        _maxEntities = maxEntities;
        Space = space;
        Registry = new EntityRegistry(maxEntities);

        var stores = new List<ISpatialStorage>(2);
        if ((space & WorldSpace.Space3D) != 0)
        {
            _transforms3D = new TransformStorage(Registry);
            _transforms3D.EnsureWorldMatricesAllocated();
            stores.Add(_transforms3D);
        }
        if ((space & WorldSpace.Space2D) != 0)
        {
            _transforms2D = new Transform2DStorage(Registry);
            stores.Add(_transforms2D);
        }
        _spatial = stores.Count > 0 ? stores.ToArray() : [];
        _waveRunner = ExecuteWaveRange;
    }

    public void Initialize(IAibouServiceProvider services)
    {
        Services = services;
        Renderer = services.GetService<RendererSubsystem>();
        Animation = services.GetService<IAnimationSystem>();
        _jobScheduler = services.GetService<JobScheduler>();

        var sharedClock = services.GetService<SimulationClock>();
        if (sharedClock is not null)
        {
            _clock = sharedClock;
        }
        _clock.TryClaimFixedStepDriver(this);

        if (Renderer?.Options.UseDefault3DPasses == true)
        {
            // Pre-create core 3D rendering component tables so parallel waves never mutate _tables lazily.
            Table<CameraData>();
            Table<DirectionalLightData>();
            Table<RenderModelData>();
            Table<AnimatorData>().Removed = OnAnimatorRemoved;

            var renderSync = new RenderSyncSystem();
            renderSync.Attach(this);
            AddSystem(renderSync);
        }

        if (HasTransforms2D && services.GetService<Aibou.Rendering.Sprites.SpriteBatch>() is not null)
        {
            Table<SpriteRenderer2D>();
            Table<Camera2D>();
            AddSystem(new Sprite2DRenderSystem());
        }
    }

    private void OnAnimatorRemoved(EntityId entity, ref AnimatorData component)
    {
        if (component.Handle.IsValid)
        {
            Animation?.DestroyInstance(component.Handle);
        }
    }

    public Entity Spawn(string? name = null, Transform? initialTransform = null)
    {
        EntityId id = Registry.Allocate();
        int slot = id.SlotIndex;
        for (int i = 0; i < _spatial.Length; i++)
        {
            _spatial[i].OnAllocated(slot);
        }
        if (initialTransform.HasValue)
        {
            Transforms.SetTransform(slot, initialTransform.Value);
        }
        if (!string.IsNullOrEmpty(name))
        {
            _names[slot] = name;
        }
        return new Entity(this, id);
    }

    public Entity Spawn(string? name, in Transform2D initialTransform)
    {
        EntityId id = Registry.Allocate();
        int slot = id.SlotIndex;
        for (int i = 0; i < _spatial.Length; i++)
        {
            _spatial[i].OnAllocated(slot);
        }
        Transforms2D.SetTransform(slot, initialTransform);
        if (!string.IsNullOrEmpty(name))
        {
            _names[slot] = name;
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

    public TActor SpawnActor<TActor>(string? name, in Transform2D initialTransform) where TActor : Actor, new()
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

    public Actor SpawnActor(string? name, in Transform2D initialTransform)
    {
        Entity entity = Spawn(name ?? "Actor", initialTransform);
        var actor = new Actor { Entity = entity, Name = name ?? "Actor" };
        _actors.Add(actor);
        _entityActors[entity.Id.SlotIndex] = actor;
        actor.OnSpawn();
        return actor;
    }

    /// <summary>
    /// Sets the parent of <paramref name="child"/> across all active spatial storages.
    /// </summary>
    public void SetParent(EntityId child, EntityId parent)
    {
        for (int i = 0; i < _spatial.Length; i++)
        {
            _spatial[i].SetParent(child, parent);
        }
    }

    /// <summary>
    /// Propagates world transforms across all active spatial storages.
    /// </summary>
    public void PropagateSpatial()
    {
        for (int i = 0; i < _spatial.Length; i++)
        {
            _spatial[i].Propagate();
        }
    }

    /// <summary>
    /// Attempts to retrieve the <see cref="Actor"/> bound to the specified live entity.
    /// </summary>
    public bool TryGetActor(EntityId id, out Actor actor)
    {
        if (IsAlive(id) && _entityActors.TryGetValue(id.SlotIndex, out var found) && found.Id == id)
        {
            actor = found;
            return true;
        }
        actor = null!;
        return false;
    }

    /// <summary>
    /// Finds the first live entity whose registered name matches <paramref name="name"/>. Intended for load-time wiring.
    /// </summary>
    public Entity FindByName(string name)
    {
        if (string.IsNullOrEmpty(name)) return default;
        foreach (var kvp in _names)
        {
            if (string.Equals(kvp.Value, name, StringComparison.Ordinal))
            {
                if (Registry.TryGetLiveId(kvp.Key, out var liveId))
                {
                    return new Entity(this, liveId);
                }
            }
        }
        return default;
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
        var animTable = Table<AnimatorData>();
        animTable.Removed ??= OnAnimatorRemoved;
        entity.Set(new AnimatorData(defHandle));
        return true;
    }

    public bool IsAlive(EntityId id) => Registry.IsValid(id);

    public string GetName(EntityId id) =>
        IsAlive(id) && _names.TryGetValue(id.SlotIndex, out var name) ? name : string.Empty;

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
        if (system is RenderSyncSystem renderSync)
        {
            renderSync.Attach(this);
        }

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

    /// <summary>
    /// Schedules a full world reset to execute safely after the current frame tick finishes.
    /// </summary>
    public void RequestReset()
    {
        if (_inTick)
        {
            _resetRequested = true;
        }
        else
        {
            Reset();
        }
    }

    /// <summary>
    /// Destroys all entities, invokes actor destruction and component removal hooks, frees all transforms while bumping generations, clears signals, and resets the simulation clock accumulator.
    /// Registered systems remain intact. Throws <see cref="InvalidOperationException"/> if invoked while <see cref="Tick"/> is executing.
    /// </summary>
    public void Reset()
    {
        if (_inTick)
            throw new InvalidOperationException("World.Reset() cannot be called while World.Tick() is executing. Use RequestReset() instead.");

        for (int i = _actors.Count - 1; i >= 0; i--)
        {
            _actors[i].OnDestroy();
        }
        _actors.Clear();
        _entityActors.Clear();

        for (int t = 0; t < _tableList.Count; t++)
        {
            _tableList[t].Clear();
        }

        for (int s = 0; s < _spatial.Length; s++)
        {
            _spatial[s].FreeAll();
        }
        Registry.FreeAll();
        _names.Clear();
        _pendingDespawn.Clear();
        Signals.Clear();
        _clock.ResetAccumulator();
        OnReset?.Invoke();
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

        _clock.BeginFrame(context.DeltaTimeSeconds, context.FrameIndex);
        float dt = _clock.DeltaTime;

        _inTick = true;
        try
        {
            Signals.Pump(this, dt);

            RunWaves(_prePhysicsWaves, dt);
            for (int i = 0; i < _actors.Count; i++)
            {
                _actors[i].OnTick(dt);
            }

            if (_clock.IsFixedStepDriver(this))
            {
                float fixedDt = _clock.FixedDeltaTime;
                while (_clock.TryConsumeFixedStep())
                {
                    for (int i = 0; i < _actors.Count; i++)
                    {
                        _actors[i].OnFixedTick(fixedDt);
                    }
                    RunWaves(_fixedPhysicsWaves, fixedDt);
                }
            }

            RunWaves(_postPhysicsWaves, dt);
            PropagateSpatial();
            RunWaves(_renderSyncWaves, dt);
            FlushPendingDespawns();
        }
        finally
        {
            _inTick = false;
        }

        if (_resetRequested)
        {
            _resetRequested = false;
            Reset();
        }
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

        for (int i = 0; i < _pendingDespawn.Count; i++)
        {
            EntityId id = _pendingDespawn[i];
            if (!Registry.IsValid(id)) continue;

            int slot = id.SlotIndex;
            if (_entityActors.Remove(slot, out var actor))
            {
                actor.OnDestroy();
                _actors.Remove(actor);
            }

            Signals.DisconnectAll(id);

            for (int t = 0; t < _tableList.Count; t++)
            {
                _tableList[t].OnEntityDestroyed(slot);
            }

            _names.Remove(slot);
            for (int s = 0; s < _spatial.Length; s++)
            {
                _spatial[s].OnFreed(slot);
            }
            Registry.Free(id);
        }
        _pendingDespawn.Clear();
    }

    public void Shutdown()
    {
        Reset();
    }

    public void Dispose() => Shutdown();
}
