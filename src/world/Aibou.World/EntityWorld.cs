using System.Collections.Concurrent;
using System.Numerics;
using Aibou.Core.Hosting;
using Aibou.Core.Jobs;
using Aibou.Core.Math;
using Aibou.Core.Time;

namespace Aibou.World;

/// <summary>
/// Manages entity lifetimes, spatial hierarchies, typed unmanaged component tables, gameplay signals, optional <see cref="Actor"/> scripts, and deterministic simulation tick phases.
/// Each frame executes in order: signal delivery, <see cref="TickPhase.PrePhysics"/>, fixed-timestep <see cref="TickPhase.FixedPhysics"/>, <see cref="TickPhase.PostPhysics"/>, world-matrix propagation, <see cref="TickPhase.RenderSync"/>, and deferred entity destruction.
/// </summary>
public sealed class EntityWorld : IEngineSubsystem, IWorldOriginShiftListener
{
    private readonly TransformStorage? _transforms3D;
    private readonly Transform2DStorage? _transforms2D;
    private readonly ISpatialStorage[] _spatial;
    private readonly Dictionary<Type, IComponentTable> _tables = new();
    private readonly List<IComponentTable> _tableList = [];
    private readonly List<IWorldSystem> _prePhysicsSystems = [];
    private readonly List<IWorldSystem> _fixedPhysicsSystems = [];
    private readonly List<IWorldSystem> _postPhysicsSystems = [];
    private readonly List<IWorldSystem> _renderSyncSystems = [];
    private readonly object _tableLock = new();
    private readonly Dictionary<IWorldSystem, SystemAccessDescriptor?> _systemAccess =
        new(ReferenceEqualityComparer.Instance);

    private SystemPhasePlan? _prePhysicsPlan;
    private SystemPhasePlan? _fixedPhysicsPlan;
    private SystemPhasePlan? _postPhysicsPlan;
    private SystemPhasePlan? _renderSyncPlan;
    private bool _plansDirty = true;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "Borrowed from host IAibouServiceProvider; the host owns JobScheduler lifetime.")]
    private JobScheduler? _jobScheduler;
    private SimulationClock _clock = new();
    private readonly Dictionary<EntityLifetime, FrameScriptScope> _scripts = new();
    /// <summary>Gets the explicit frame boundaries and session script scope for this world.</summary>
    public FrameScheduler Frames { get; }

    /// <summary>Gets a scope cancelled before this exact entity lifetime is retired.</summary>
    public FrameScriptScope ScriptsFor(EntityLifetime lifetime)
    {
        using var lane = EnterMutation();
        if (!Registry.IsAlive(lifetime))
        {
            throw new InvalidOperationException("The script owner has retired.");
        }
        if (!_scripts.TryGetValue(lifetime, out var scope))
        {
            scope = new(lifetime.Serial);
            _scripts.Add(lifetime, scope);
        }
        return scope;
    }

    private readonly List<Actor> _actors = [];
    private readonly Dictionary<int, Actor> _entityActors = new();
    private readonly List<EntityId> _pendingDespawn = [];
    private readonly ConcurrentQueue<(Action<EntityWorld> Execute, Action? OnDiscarded)> _commands = new();
    private readonly object _commandSignalLock = new();
    private TaskCompletionSource? _commandSignal;
    private bool _shutdown;
    private int _committing;
    private readonly Dictionary<int, string> _names = new();
    private readonly long _diagnosticsWorldId;

    private bool _inTick;
    private bool _resetRequested;
    private int _owner;

    internal readonly struct Mutation(EntityWorld? world) : IDisposable
    {
        internal bool Acquired => world is not null;
        public void Dispose()
        {
            if (world is not null)
            {
                Volatile.Write(ref world._owner, 0);
            }
        }
    }

    internal Mutation EnterMutation(bool phase = false)
    {
        int caller = Environment.CurrentManagedThreadId;
        if (SystemOutput.Current?.Access is not null || JobScheduler.InRange ||
            (!phase && JobScheduler.InJob && Volatile.Read(ref _owner) != caller))
        {
            throw new InvalidOperationException("Queue structural changes from declared systems and jobs.");
        }
        int owner = Interlocked.CompareExchange(ref _owner, caller, 0);
        if (owner == 0)
        {
            return new(this);
        }
        if (owner != caller || (phase && _inTick))
        {
            throw new InvalidOperationException("The world mutation lane is already occupied.");
        }
        return default;
    }

    internal void CheckAccess(Type component, bool write)
    {
        var output = SystemOutput.Current;
        if (output is not null && ReferenceEquals(output.World, this) && output.Access is { } access)
        {
            if (write ? !access.AllowsWrite(component) : !access.AllowsRead(component))
            {
                throw new InvalidOperationException($"System attempted an undeclared {(write ? "write" : "read")} of {component.Name}.");
            }
            return;
        }
        int owner = Volatile.Read(ref _owner);
        if ((owner != 0 && owner != Environment.CurrentManagedThreadId) || (JobScheduler.InJob && output is null && owner == 0))
        {
            throw new InvalidOperationException("World data requires lane ownership or declared system access.");
        }
    }

    /// <summary>Gets the stable identifier used to register and diagnose this world subsystem.</summary>
    public string Name => "Aibou.World";
    /// <summary>Gets the execution order.</summary>
    public int ExecutionOrder => -20;

    /// <summary>Gets the entity registry that allocates generational entity identifiers for this world.</summary>
    public EntityRegistry Registry { get; }
    /// <summary>Gets the spatial domains enabled for this world.</summary>
    public WorldSpace Space { get; }
    /// <summary>Reports whether 3D transform storage was enabled when this world was created.</summary>
    public bool HasTransforms3D => _transforms3D is not null;
    /// <summary>Reports whether 2D transform storage was enabled when this world was created.</summary>
    public bool HasTransforms2D => _transforms2D is not null;

    /// <summary>Gets 3D transform storage; throws <see cref="InvalidOperationException"/> if this world was created without <see cref="WorldSpace.Space3D"/>.</summary>
    public TransformStorage Transforms => _transforms3D
        ?? throw new InvalidOperationException("World created without Space3D; use Transforms2D / Transform2D component.");

    /// <summary>Gets 2D transform storage; throws <see cref="InvalidOperationException"/> if this world was created without <see cref="WorldSpace.Space2D"/>.</summary>
    public Transform2DStorage Transforms2D => _transforms2D
        ?? throw new InvalidOperationException("World created without Space2D; use Transforms / Space3D.");

    /// <summary>Gets the signal bus used to publish and deliver gameplay signals in this world.</summary>
    public SignalBus Signals { get; } = new();
    /// <summary>Gets the simulation clock that drives this world's fixed-step phase.</summary>
    public SimulationClock Clock => _clock;
    /// <summary>Gets the host service provider supplied when this world is initialized.</summary>
    public IAibouServiceProvider Services { get; private set; } = null!;

    /// <summary>
    /// Raised at the end of <see cref="Reset"/> so external subsystems (such as physics) can drain transient queues.
    /// </summary>
    public event Action? OnReset;

    /// <summary>Gets or sets the fixed simulation-step duration in seconds.</summary>
    public float FixedTimestep { get => _clock.FixedDeltaTime; set => _clock.FixedDeltaTime = value; }
    /// <summary>Gets or sets the multiplier applied to simulation time; zero pauses simulation time without changing <see cref="IsPaused"/>.</summary>
    public float TimeScale { get => _clock.TimeScale; set => _clock.TimeScale = value; }
    /// <summary>Gets or sets whether simulation steps are paused.</summary>
    public bool IsPaused { get => _clock.IsPaused; set => _clock.IsPaused = value; }
    /// <summary>Gets the number of currently live entities.</summary>
    public int EntityCount => Registry.ActiveCount;

    /// <summary>Queues a world mutation for the next commit boundary.</summary>
    public void EnqueueCommand(Action<EntityWorld> command, Action? onDiscarded = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (SystemOutput.Current is { } output && ReferenceEquals(output.World, this))
        {
            output.Add(execute: command, discard: onDiscarded);
            return;
        }
        lock (_commandSignalLock)
        {
            ObjectDisposedException.ThrowIf(_shutdown, this);
            _commands.Enqueue((command, onDiscarded));
            _commandSignal?.TrySetResult();
            _commandSignal = null;
        }
    }

    /// <summary>Commits queued world mutations outside a simulation tick.</summary>
    [Aibou.Core.Diagnostics.WorldMutation, Aibou.Core.Diagnostics.FrameThreadOnly]
    public int CommitCommands()
    {
        using var lane = EnterMutation();
        if (_inTick || Interlocked.CompareExchange(ref _committing, 1, 0) != 0)
        {
            throw new InvalidOperationException("World commands cannot be committed during a tick or another commit.");
        }

        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _shutdown), this);
            int committed = 0;
            while (_commands.TryDequeue(out var command))
            {
                command.Execute(this);
                committed++;
            }
            return committed;
        }
        finally { Volatile.Write(ref _committing, 0); }
    }

    /// <summary>Waits for prepared work without blocking the simulation thread.</summary>
    public Task WaitForCommandAsync(CancellationToken cancellationToken = default)
    {
        lock (_commandSignalLock)
        {
            ObjectDisposedException.ThrowIf(_shutdown, this);
            if (!_commands.IsEmpty)
            {
                return Task.CompletedTask;
            }

            _commandSignal ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return _commandSignal.Task.WaitAsync(cancellationToken);
        }
    }

    /// <summary>Retires deferred entity destruction at a safe mutation boundary.</summary>
    public void RetireCommands()
    {
        using var lane = EnterMutation();
        if (_inTick)
        {
            throw new InvalidOperationException("World commands cannot be retired while a world tick is executing.");
        }

        FlushPendingDespawns();
    }

    /// <summary>Initializes a new instance of <see cref="EntityWorld"/>.</summary>
    public EntityWorld(int maxEntities = 131072, WorldSpace space = WorldSpace.Space3D)
    {
        Space = space;
        Frames = new()
        {
            Clock = _clock,
            AcquireLane = AcquireFrameLane,
            ReleaseLane = ReleaseFrameLane
        };
        Registry = new EntityRegistry(maxEntities) { World = this };

        var stores = new List<ISpatialStorage>(2);
        if ((space & WorldSpace.Space3D) != 0)
        {
            _transforms3D = new TransformStorage(Registry, this);
            _transforms3D.EnsureWorldMatricesAllocated();
            stores.Add(_transforms3D);
        }
        if ((space & WorldSpace.Space2D) != 0)
        {
            _transforms2D = new Transform2DStorage(Registry, this);
            stores.Add(_transforms2D);
        }
        _spatial = stores.Count > 0 ? stores.ToArray() : [];
        _diagnosticsWorldId = WorldDiagnostics.Register(this);
    }

    private bool AcquireFrameLane() => EnterMutation().Acquired;
    private void ReleaseFrameLane() => Volatile.Write(ref _owner, 0);

    /// <summary>Initializes world features and captures host services before the world begins ticking.</summary>
    public void Initialize(IAibouServiceProvider services)
    {
        Services = services;
        _jobScheduler = services.GetService<JobScheduler>();
        _plansDirty = true;
        _transforms3D?.SetJobScheduler(_jobScheduler);
        _transforms2D?.SetJobScheduler(_jobScheduler);

        var sharedClock = services.GetService<SimulationClock>();
        if (sharedClock is not null)
        {
            _clock = sharedClock;
            Frames.Clock = sharedClock;
        }
        _clock.TryClaimFixedStepDriver(this);

        foreach (IWorldFeature feature in services.GetServices<IWorldFeature>())
        {
            feature.Configure(this, services);
        }
    }

    /// <summary>Allocates a live entity, initializes enabled spatial storage, and optionally assigns its name and 3D transform.</summary>
    /// <param name="name">Optional name for load-time lookup.</param>
    /// <param name="initialTransform">Optional initial 3D local transform.</param>
    /// <exception cref="InvalidOperationException">The entity registry has reached its configured capacity.</exception>
    [Aibou.Core.Diagnostics.WorldMutation]
    public Entity Spawn(string? name = null, Transform? initialTransform = null)
    {
        using var lane = EnterMutation();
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

    /// <summary>Allocates a live entity, initializes enabled spatial storage, and assigns its 2D transform.</summary>
    /// <param name="name">Optional name for load-time lookup.</param>
    /// <param name="initialTransform">Initial 2D local transform.</param>
    /// <exception cref="InvalidOperationException">The entity registry has reached its configured capacity.</exception>
    [Aibou.Core.Diagnostics.WorldMutation]
    public Entity Spawn(string? name, in Transform2D initialTransform)
    {
        using var lane = EnterMutation();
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

    /// <summary>Creates an actor and entity, registers the actor, then invokes <see cref="Actor.OnSpawn"/> immediately.</summary>
    /// <param name="name">Optional actor and entity name; defaults to the actor type name.</param>
    /// <param name="initialTransform">Optional initial 3D local transform.</param>
    [Aibou.Core.Diagnostics.WorldMutation]
    public TActor SpawnActor<TActor>(string? name = null, Transform? initialTransform = null) where TActor : Actor, new()
    {
        using var lane = EnterMutation();
        Entity entity = Spawn(name ?? typeof(TActor).Name, initialTransform);
        var actor = new TActor { Entity = entity, Name = name ?? typeof(TActor).Name };
        _actors.Add(actor);
        _entityActors[entity.Id.SlotIndex] = actor;
        actor.OnSpawn();
        return actor;
    }

    /// <summary>Creates an actor and entity, registers the actor, then invokes <see cref="Actor.OnSpawn"/> immediately.</summary>
    /// <param name="name">Optional actor and entity name; defaults to the actor type name.</param>
    /// <param name="initialTransform">Initial 2D local transform.</param>
    [Aibou.Core.Diagnostics.WorldMutation]
    public TActor SpawnActor<TActor>(string? name, in Transform2D initialTransform) where TActor : Actor, new()
    {
        using var lane = EnterMutation();
        Entity entity = Spawn(name ?? typeof(TActor).Name, initialTransform);
        var actor = new TActor { Entity = entity, Name = name ?? typeof(TActor).Name };
        _actors.Add(actor);
        _entityActors[entity.Id.SlotIndex] = actor;
        actor.OnSpawn();
        return actor;
    }

    /// <summary>Creates a base <see cref="Actor"/> and entity, registers it, then invokes <see cref="Actor.OnSpawn"/> immediately.</summary>
    /// <param name="name">Optional actor and entity name; defaults to <c>Actor</c>.</param>
    /// <param name="initialTransform">Optional initial 3D local transform.</param>
    [Aibou.Core.Diagnostics.WorldMutation]
    public Actor SpawnActor(string? name = null, Transform? initialTransform = null)
    {
        using var lane = EnterMutation();
        Entity entity = Spawn(name ?? "Actor", initialTransform);
        var actor = new Actor { Entity = entity, Name = name ?? "Actor" };
        _actors.Add(actor);
        _entityActors[entity.Id.SlotIndex] = actor;
        actor.OnSpawn();
        return actor;
    }

    /// <summary>Creates a base <see cref="Actor"/> and entity, registers it, then invokes <see cref="Actor.OnSpawn"/> immediately.</summary>
    /// <param name="name">Optional actor and entity name; defaults to <c>Actor</c>.</param>
    /// <param name="initialTransform">Initial 2D local transform.</param>
    [Aibou.Core.Diagnostics.WorldMutation]
    public Actor SpawnActor(string? name, in Transform2D initialTransform)
    {
        using var lane = EnterMutation();
        Entity entity = Spawn(name ?? "Actor", initialTransform);
        var actor = new Actor { Entity = entity, Name = name ?? "Actor" };
        _actors.Add(actor);
        _entityActors[entity.Id.SlotIndex] = actor;
        actor.OnSpawn();
        return actor;
    }

    /// <summary>
    /// Sets the parent of <paramref name="child"/> across all active spatial storages.
    /// Pass <see cref="EntityId.Invalid"/> to detach. Stale IDs and cycles are rejected before any storage changes.
    /// </summary>
    public void SetParent(EntityId child, EntityId parent)
    {
        using var lane = EnterMutation();
        if (_transforms3D is not null)
        {
            WorldAccessGuard.CheckWrite(this, typeof(Transform3DAccess));
        }
        if (_transforms2D is not null)
        {
            WorldAccessGuard.CheckWrite(this, typeof(Transform2DAccess));
        }
        int slot = child.SlotIndex;
        int parentSlot = TransformHierarchy.ResolveParent(Registry, child, parent);
        _transforms3D?.Hierarchy.Validate(slot, parentSlot);
        _transforms2D?.Hierarchy.Validate(slot, parentSlot);
        _transforms3D?.Hierarchy.Reparent(slot, parentSlot);
        _transforms3D?.MarkDirty(slot);
        _transforms2D?.Hierarchy.Reparent(slot, parentSlot);
        _transforms2D?.MarkDirty(slot);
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
    /// Shifts all active 3D and 2D root entity transforms by <paramref name="localShiftDelta"/> with zero allocations.
    /// </summary>
    public void ShiftOrigin(Vector3 localShiftDelta)
    {
        _transforms3D?.ShiftOrigin(localShiftDelta);
        _transforms2D?.ShiftOrigin(new Vector2(localShiftDelta.X, localShiftDelta.Y));
    }

    /// <inheritdoc />
    public void OnOriginShifted(Vector3 localShiftDelta, in WorldOrigin newOrigin) => ShiftOrigin(localShiftDelta);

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
        if (string.IsNullOrEmpty(name))
        {
            return default;
        }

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

    /// <summary>Determines whether this instance is alive.</summary>
    public bool IsAlive(EntityId id) => Registry.IsValid(id);

    /// <summary>Returns the registered name for a live entity, or an empty string when it has no name or is no longer alive.</summary>
    public string GetName(EntityId id) =>
        IsAlive(id) && _names.TryGetValue(id.SlotIndex, out var name) ? name : string.Empty;

    internal IComponentTable[] SnapshotTables()
    {
        lock (_tableLock)
        {
            return [.. _tableList];
        }
    }

    /// <summary>Returns the component table for <typeparamref name="T"/>, creating it on first access.</summary>
    public ComponentTable<T> Table<T>() where T : unmanaged
    {
        lock (_tableLock)
        {
            Type key = typeof(T);
            if (_tables.TryGetValue(key, out var existing))
            {
                return (ComponentTable<T>)existing;
            }

            var table = new ComponentTable<T>(Registry, this);
            _tables[key] = table;
            _tableList.Add(table);
            return table;
        }
    }

    /// <summary>Creates a typed two-component join; choose deterministic slot order or the fastest dense-table order explicitly.</summary>
    public ComponentJoin<T1, T2> Join<T1, T2>(JoinIterationOrder order)
        where T1 : unmanaged
        where T2 : unmanaged
    {
        WorldAccessGuard.CheckRead(this, typeof(T1));
        WorldAccessGuard.CheckRead(this, typeof(T2));
        return new ComponentJoin<T1, T2>(this, Registry, Table<T1>(), Table<T2>(), order);
    }

    /// <summary>Creates a typed three-component join; choose deterministic slot order or the fastest dense-table order explicitly.</summary>
    public ComponentJoin<T1, T2, T3> Join<T1, T2, T3>(JoinIterationOrder order)
        where T1 : unmanaged
        where T2 : unmanaged
        where T3 : unmanaged
    {
        WorldAccessGuard.CheckRead(this, typeof(T1));
        WorldAccessGuard.CheckRead(this, typeof(T2));
        WorldAccessGuard.CheckRead(this, typeof(T3));
        return new ComponentJoin<T1, T2, T3>(
            this, Registry, Table<T1>(), Table<T2>(), Table<T3>(), order);
    }

    /// <summary>Registers a system in its declared phase and rebuilds execution plans before the next tick.</summary>
    /// <exception cref="InvalidOperationException">A world tick is in progress.</exception>
    public void AddSystem(IWorldSystem system)
    {
        using var lane = EnterMutation();
        ArgumentNullException.ThrowIfNull(system);
        if (_inTick)
        {
            throw new InvalidOperationException("Register world systems between ticks, not during system execution.");
        }

        SystemAccessDescriptor? access = system.Access;
        access?.Freeze();
        if (_systemAccess.TryGetValue(system, out SystemAccessDescriptor? registeredAccess)
            && !ReferenceEquals(registeredAccess, access))
        {
            throw new InvalidOperationException("A registered system cannot replace its access descriptor.");
        }
        _systemAccess[system] = access;
        switch (system.Phase)
        {
            case TickPhase.PrePhysics:
                _prePhysicsSystems.Add(system);
                break;
            case TickPhase.FixedPhysics:
                _fixedPhysicsSystems.Add(system);
                break;
            case TickPhase.PostPhysics:
                _postPhysicsSystems.Add(system);
                break;
            case TickPhase.RenderSync:
                _renderSyncSystems.Add(system);
                break;
        }
        _plansDirty = true;
    }

    /// <summary>Schedules a live entity for destruction at the next safe mutation boundary.</summary>
    [Aibou.Core.Diagnostics.WorldMutation]
    public void Despawn(EntityId id)
    {
        if (SystemOutput.Current is { } output && ReferenceEquals(output.World, this))
        {
            if (id.IsValid)
            {
                output.Add(despawn: id);
            }
            return;
        }
        using var lane = EnterMutation();
        MergeDespawn(id);
    }

    internal void MergeDespawn(EntityId id)
    {
        if (!IsAlive(id))
        {
            return;
        }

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
        using var lane = EnterMutation();
        if (_inTick)
        {
            throw new InvalidOperationException("World.Reset() cannot be called while World.Tick() is executing. Use RequestReset() instead.");
        }

        foreach (var scope in _scripts.Values)
        {
            scope.Dispose();
        }
        _scripts.Clear();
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
        while (_commands.TryDequeue(out var command))
        {
            command.OnDiscarded?.Invoke();
        }

        Signals.Clear();
        _clock.ResetAccumulator();
        OnReset?.Invoke();
    }

    /// <summary>
    /// Begins a simulation frame by rebuilding dirty system plans, pumping gameplay signals, executing <see cref="TickPhase.PrePhysics"/> systems, and invoking <see cref="Actor.OnTick"/>.
    /// </summary>
    /// <param name="variableDt">The variable frame delta time in seconds.</param>
    public void BeginFrame(float variableDt)
    {
        using var lane = EnterMutation(phase: true);
        CommitCommands();
        EnsurePlansBuilt();

        _inTick = true;
        try
        {
            Signals.Pump(this, variableDt);
            Frames.PumpReal();
            Frames.BeginFrame();
            _prePhysicsPlan?.Run(_jobScheduler, variableDt);
            for (int i = 0; i < _actors.Count; i++)
            {
                _actors[i].OnTick(variableDt);
            }
        }
        finally
        {
            _inTick = false;
        }
    }

    /// <summary>
    /// Executes exactly one fixed-timestep simulation step (<see cref="Actor.OnFixedTick"/> and the <see cref="TickPhase.FixedPhysics"/> plan) without mutating the <see cref="SimulationClock"/> accumulator.
    /// </summary>
    /// <param name="fixedDt">The fixed simulation step duration in seconds.</param>
    public void StepFixed(float fixedDt)
    {
        using var lane = EnterMutation(phase: true);
        EnsurePlansBuilt();

        _inTick = true;
        try
        {
            Frames.StepFixed();
            for (int i = 0; i < _actors.Count; i++)
            {
                _actors[i].OnFixedTick(fixedDt);
            }
            _fixedPhysicsPlan?.Run(_jobScheduler, fixedDt);
        }
        finally
        {
            _inTick = false;
        }
    }

    /// <summary>
    /// Runs the <see cref="TickPhase.PostPhysics"/> plan, propagates spatial hierarchies, runs the <see cref="TickPhase.RenderSync"/> plan, and flushes deferred entity despawns.
    /// </summary>
    /// <param name="variableDt">The variable frame delta time in seconds.</param>
    public void EndFrame(float variableDt)
    {
        using var lane = EnterMutation(phase: true);
        EnsurePlansBuilt();

        _inTick = true;
        try
        {
            _postPhysicsPlan?.Run(_jobScheduler, variableDt);
            PropagateSpatial();
            _renderSyncPlan?.Run(_jobScheduler, variableDt);
            Frames.EndFrame();
            foreach (var scope in _scripts.Values)
            {
                scope.Observe();
            }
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

    /// <summary>Advances this subsystem for the current frame.</summary>
    public void Tick(FrameContext context)
    {
        using var lane = EnterMutation(phase: true);
        _clock.BeginFrame(context.DeltaTimeSeconds, context.FrameIndex);
        float dt = _clock.DeltaTime;

        BeginFrame(dt);

        if (_clock.IsFixedStepDriver(this))
        {
            float fixedDt = _clock.FixedDeltaTime;
            while (_clock.TryConsumeFixedStep())
            {
                StepFixed(fixedDt);
            }
        }

        EndFrame(dt);
    }

    private void EnsurePlansBuilt()
    {
        if (!_plansDirty)
        {
            return;
        }

        _prePhysicsPlan = BuildPlan(_prePhysicsSystems);
        _fixedPhysicsPlan = BuildPlan(_fixedPhysicsSystems);
        _postPhysicsPlan = BuildPlan(_postPhysicsSystems);
        _renderSyncPlan = BuildPlan(_renderSyncSystems);
        _plansDirty = false;
    }

    private SystemPhasePlan? BuildPlan(List<IWorldSystem> systems) =>
        systems.Count == 0 ? null : new SystemPhasePlan(this, systems, _jobScheduler is { WorkerCount: > 0 });

    internal SystemAccessDescriptor? RegisteredAccess(IWorldSystem system)
    {
        if (!_systemAccess.TryGetValue(system, out SystemAccessDescriptor? access)
            || !ReferenceEquals(access, system.Access))
        {
            throw new InvalidOperationException("A registered system cannot replace its access descriptor.");
        }
        return access;
    }

    internal void ExecuteSystem(IWorldSystem system, float deltaTime)
    {
        RegisteredAccess(system);
        system.Execute(this, deltaTime);
    }

    private void FlushPendingDespawns()
    {
        if (_pendingDespawn.Count == 0)
        {
            return;
        }

        for (int i = 0; i < _pendingDespawn.Count; i++)
        {
            EntityId id = _pendingDespawn[i];
            if (!Registry.IsValid(id))
            {
                continue;
            }

            int slot = id.SlotIndex;
            if (_scripts.Remove(Registry.GetLifetime(id), out var scope))
            {
                scope.Dispose();
            }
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

    /// <summary>Closes the command queue, cancels waiters and resets the world once. Use Reset for a reusable world.</summary>
    public void Shutdown()
    {
        using var lane = EnterMutation();
        lock (_commandSignalLock)
        {
            if (_shutdown)
            {
                return;
            }

            if (_inTick || Interlocked.CompareExchange(ref _committing, 1, 0) != 0)
            {
                throw new InvalidOperationException("Cannot shut down a world during a tick or commit.");
            }

            Volatile.Write(ref _shutdown, true);
            Volatile.Write(ref _committing, 0);
            _commandSignal?.TrySetCanceled();
            _commandSignal = null;
        }
        try
        {
            Reset();
        }
        finally
        {
            Frames.Dispose();
            WorldDiagnostics.Unregister(_diagnosticsWorldId);
        }
    }

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose() => Shutdown();
}
