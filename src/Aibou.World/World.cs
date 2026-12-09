using Aibou.Animation;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;

namespace Aibou.World;

/// <summary>
/// Dual-Gear NT Executive World subsystem:
/// - Object Manager: generational EntityId handles, contiguous TransformStorage, deferred despawn
/// - Gear 1 ("Brrrrr"): unmanaged ComponentTable&lt;T&gt; sparse sets + phase-scheduled IWorldSystem
/// - Gear 2 (Ergonomic): idiomatic C# IEntityBehavior attachments + optional AActor-style Actor facade
/// - Phase Scheduler: PrePhysics -> FixedPhysics (accumulator) -> PostPhysics -> Transforms -> RenderSync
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

    private readonly List<IEntityBehavior> _behaviors = [];
    private readonly Dictionary<int, List<IEntityBehavior>> _entityBehaviors = new();
    private readonly List<EntityId> _pendingDespawn = [];
    private readonly Dictionary<int, string> _names = new();

    private float _fixedAccumulator;

    public string Name => "Aibou.World";
    public int ExecutionOrder => -20; // Runs before Animation (-10) and Rendering (100)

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
    }

    public void Initialize(IAibouServiceProvider services)
    {
        Services = services;
        Renderer = services.GetService<RendererSubsystem>();
        Animation = services.GetService<IAnimationSystem>();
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
        var actor = new TActor { Name = name ?? typeof(TActor).Name };
        AddBehavior(entity.Id, actor);
        return actor;
    }

    public Actor SpawnActor(string? name = null, Transform? initialTransform = null)
    {
        Entity entity = Spawn(name ?? "Actor", initialTransform);
        var actor = new Actor { Name = name ?? "Actor" };
        AddBehavior(entity.Id, actor);
        return actor;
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
    }

    public T AddBehavior<T>(EntityId id) where T : class, IEntityBehavior, new() =>
        AddBehavior(id, new T());

    public T AddBehavior<T>(EntityId id, T behavior) where T : class, IEntityBehavior
    {
        if (!IsAlive(id))
            throw new InvalidOperationException($"Cannot attach behavior to dead/invalid entity {id}.");

        behavior.Entity = new Entity(this, id);
        _behaviors.Add(behavior);
        if (!_entityBehaviors.TryGetValue(id.SlotIndex, out var list))
        {
            list = new List<IEntityBehavior>(2);
            _entityBehaviors[id.SlotIndex] = list;
        }
        list.Add(behavior);
        behavior.OnAttach();
        return behavior;
    }

    public T? GetBehavior<T>(EntityId id) where T : class, IEntityBehavior
    {
        if (!_entityBehaviors.TryGetValue(id.SlotIndex, out var list)) return null;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] is T match) return match;
        }
        return null;
    }

    public void Despawn(EntityId id)
    {
        if (!IsAlive(id)) return;
        _pendingDespawn.Add(id);
    }

    public void Tick(FrameContext context)
    {
        float dt = IsPaused ? 0f : (float)context.DeltaTimeSeconds * TimeScale;

        // 1. PrePhysics systems + Gear-2 behavior ticks
        RunSystems(_prePhysicsSystems, dt);
        for (int i = 0; i < _behaviors.Count; i++)
        {
            _behaviors[i].OnTick(dt);
        }

        // 2. Deterministic FixedPhysics accumulator
        if (dt > 0f && _fixedPhysicsSystems.Count > 0 && FixedTimestep > 0f)
        {
            _fixedAccumulator = System.Math.Min(_fixedAccumulator + dt, FixedTimestep * 4f);
            while (_fixedAccumulator >= FixedTimestep)
            {
                RunSystems(_fixedPhysicsSystems, FixedTimestep);
                _fixedAccumulator -= FixedTimestep;
            }
        }

        // 3. PostPhysics systems (camera follow, constraints, procedural motion)
        RunSystems(_postPhysicsSystems, dt);

        // 4. Contiguous DOD transform hierarchy propagation (0 managed allocations)
        Transforms.PropagateWorldMatrices();

        // 5. RenderSync systems + behavior engine sync (0 managed allocations)
        RunSystems(_renderSyncSystems, dt);
        for (int i = 0; i < _behaviors.Count; i++)
        {
            _behaviors[i].OnSyncToEngine();
        }

        // 6. Deferred safe despawn
        FlushPendingDespawns();
    }

    private void RunSystems(List<IWorldSystem> systems, float dt)
    {
        for (int i = 0; i < systems.Count; i++)
        {
            systems[i].Execute(this, dt);
        }
    }

    private void FlushPendingDespawns()
    {
        if (_pendingDespawn.Count == 0) return;

        for (int i = 0; i < _pendingDespawn.Count; i++)
        {
            EntityId id = _pendingDespawn[i];
            if (!Transforms.IsValid(id)) continue;

            int slot = id.SlotIndex;
            if (_entityBehaviors.Remove(slot, out var list))
            {
                for (int b = list.Count - 1; b >= 0; b--)
                {
                    var beh = list[b];
                    beh.OnDetach();
                    _behaviors.Remove(beh);
                }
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
        for (int i = _behaviors.Count - 1; i >= 0; i--)
        {
            _behaviors[i].OnDetach();
        }
        _behaviors.Clear();
        _entityBehaviors.Clear();
        _pendingDespawn.Clear();
        _names.Clear();
        for (int t = 0; t < _tableList.Count; t++)
        {
            _tableList[t].Clear();
        }
    }

    public void Dispose() => Shutdown();
}
