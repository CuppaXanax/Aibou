using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Aibou.Core.Math;
using Aibou.World;

namespace Aibou.Levels.Streaming;

/// <summary>
/// Manages spatial cell level streaming with hysteresis (<see cref="LevelStreamingManifest.LoadRadius"/> vs <see cref="LevelStreamingManifest.UnloadRadius"/>),
/// asynchronous cell loading, persistence hooks, floating-origin tracking (<see cref="IWorldOriginShiftListener"/>),
/// and zero steady-state managed allocations when no cell transitions occur.
/// </summary>
public sealed class LevelStreamer : IWorldOriginShiftListener, IDisposable
{
    private struct CellSlot
    {
        public LevelCellCoord Coord;
        public string LevelUri;
        public double GlobalX;
        public double GlobalY;
        public double GlobalZ;
        public Vector3 LocalOffset;
        public LevelCellState State;
        public bool PendingUnload;
        public bool LevelReferenceHeld;
        public LevelInstance? Instance;
        public Task? InFlightTask;
    }

    private readonly EntityWorld _world;
    private readonly LevelLoader _levelLoader;
    private readonly ILevelCellPersistence? _persistence;
    private readonly CellSlot[] _cells;
    private readonly Dictionary<LevelCellCoord, int> _coordToIndex;
    private readonly float _loadRadiusSq;
    private readonly float _unloadRadiusSq;
    private readonly Lock _stateLock = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private WorldOrigin _currentOrigin;
    private int _loadedCellCount;
    private int _loadingCellCount;
    private bool _disposed;

    /// <summary>
    /// Gets the number of cells currently in the <see cref="LevelCellState.Loaded"/> state.
    /// </summary>
    public int LoadedCellCount => Volatile.Read(ref _loadedCellCount);

    /// <summary>
    /// Gets the number of cells currently in the <see cref="LevelCellState.Loading"/> state.
    /// </summary>
    public int LoadingCellCount => Volatile.Read(ref _loadingCellCount);

    /// <summary>
    /// Gets the current double-precision global floating origin tracked by this streamer.
    /// </summary>
    public WorldOrigin CurrentOrigin
    {
        get
        {
            lock (_stateLock)
            {
                return _currentOrigin;
            }
        }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="LevelStreamer"/> class.
    /// </summary>
    /// <param name="world">The target <see cref="EntityWorld"/> populated and cleaned up by streamed cells.</param>
    /// <param name="levelLoader">The <see cref="LevelLoader"/> used to load cell level documents.</param>
    /// <param name="manifest">The streaming manifest describing cell coordinates, URIs, world offsets, and hysteresis radii.</param>
    /// <param name="persistence">An optional <see cref="ILevelCellPersistence"/> callback receiver invoked on cell load and unload.</param>
    /// <param name="initialOrigin">The initial global <see cref="WorldOrigin"/> matching the manifest's coordinate frame.</param>
    public LevelStreamer(
        EntityWorld world,
        LevelLoader levelLoader,
        LevelStreamingManifest manifest,
        ILevelCellPersistence? persistence = null,
        WorldOrigin initialOrigin = default)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(levelLoader);
        ArgumentNullException.ThrowIfNull(manifest);

        if (manifest.CellSize <= 0f || !float.IsFinite(manifest.CellSize))
        {
            throw new ArgumentOutOfRangeException(nameof(manifest), "Manifest CellSize must be finite and positive.");
        }

        if (manifest.LoadRadius < 0f || !float.IsFinite(manifest.LoadRadius))
        {
            throw new ArgumentOutOfRangeException(nameof(manifest), "Manifest LoadRadius must be finite and non-negative.");
        }

        if (manifest.UnloadRadius < manifest.LoadRadius || !float.IsFinite(manifest.UnloadRadius))
        {
            throw new ArgumentOutOfRangeException(nameof(manifest), "Manifest UnloadRadius must be finite and greater than or equal to LoadRadius.");
        }

        _world = world;
        _levelLoader = levelLoader;
        _persistence = persistence;
        _currentOrigin = initialOrigin;
        _loadRadiusSq = manifest.LoadRadius * manifest.LoadRadius;
        _unloadRadiusSq = manifest.UnloadRadius * manifest.UnloadRadius;

        LevelCellDescriptor[] descriptors = manifest.Cells ?? [];
        _cells = new CellSlot[descriptors.Length];
        _coordToIndex = new Dictionary<LevelCellCoord, int>(descriptors.Length);

        for (int i = 0; i < descriptors.Length; i++)
        {
            LevelCellDescriptor desc = descriptors[i]
                ?? throw new ArgumentException($"Manifest contains a null cell descriptor at index {i}.", nameof(manifest));
            if (string.IsNullOrWhiteSpace(desc.LevelUri))
            {
                throw new ArgumentException($"Manifest cell {desc.Coord.ToKey()} has an empty LevelUri.", nameof(manifest));
            }

            if (!_coordToIndex.TryAdd(desc.Coord, i))
            {
                throw new ArgumentException($"Manifest contains duplicate cell coordinate {desc.Coord.ToKey()}.", nameof(manifest));
            }

            _cells[i] = new CellSlot
            {
                Coord = desc.Coord,
                LevelUri = desc.LevelUri,
                GlobalX = initialOrigin.X + desc.WorldOffset.X,
                GlobalY = initialOrigin.Y + desc.WorldOffset.Y,
                GlobalZ = initialOrigin.Z + desc.WorldOffset.Z,
                LocalOffset = desc.WorldOffset,
                State = LevelCellState.Unloaded
            };
        }

        _world.OnReset += OnWorldReset;
    }

    /// <summary>
    /// Returns the current <see cref="LevelCellState"/> of the cell at <paramref name="coord"/>,
    /// or <see cref="LevelCellState.Unloaded"/> if <paramref name="coord"/> is not registered in the manifest.
    /// </summary>
    /// <param name="coord">The spatial cell coordinate.</param>
    /// <returns>The current lifecycle state of the cell.</returns>
    public LevelCellState GetCellState(LevelCellCoord coord)
    {
        if (!_coordToIndex.TryGetValue(coord, out int index))
        {
            return LevelCellState.Unloaded;
        }

        lock (_stateLock)
        {
            return _cells[index].State;
        }
    }

    /// <summary>
    /// Attempts to retrieve the active <see cref="LevelInstance"/> for a currently loaded cell.
    /// </summary>
    /// <param name="coord">The spatial cell coordinate.</param>
    /// <param name="instance">Receives the loaded <see cref="LevelInstance"/> when the cell is loaded; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if the cell is currently loaded; otherwise <see langword="false"/>.</returns>
    public bool TryGetLoadedInstance(LevelCellCoord coord, [NotNullWhen(true)] out LevelInstance? instance)
    {
        if (!_coordToIndex.TryGetValue(coord, out int index))
        {
            instance = null;
            return false;
        }

        lock (_stateLock)
        {
            if (_cells[index].State == LevelCellState.Loaded && _cells[index].Instance is { } loaded)
            {
                instance = loaded;
                return true;
            }
        }

        instance = null;
        return false;
    }

    /// <inheritdoc />
    public void OnOriginShifted(Vector3 localShiftDelta, in WorldOrigin newOrigin)
    {
        lock (_stateLock)
        {
            _currentOrigin = newOrigin;
            for (int i = 0; i < _cells.Length; i++)
            {
                _cells[i].LocalOffset = new Vector3(
                    (float)(_cells[i].GlobalX - newOrigin.X),
                    (float)(_cells[i].GlobalY - newOrigin.Y),
                    (float)(_cells[i].GlobalZ - newOrigin.Z));
            }
        }
    }

    /// <summary>
    /// Evaluates cell distances relative to <paramref name="focalLocalPosition"/> with load/unload hysteresis,
    /// starting asynchronous loads for entering cells and despawning exiting cells.
    /// Allocates 0 bytes when no cell transitions occur.
    /// </summary>
    /// <param name="focalLocalPosition">The focal point (such as player or camera) in current local-space coordinates.</param>
    public void Update(Vector3 focalLocalPosition)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        for (int i = 0; i < _cells.Length; i++)
        {
            LevelCellState state;
            Vector3 localOffset;
            lock (_stateLock)
            {
                state = _cells[i].State;
                localOffset = _cells[i].LocalOffset;
            }

            float distSq = Vector3.DistanceSquared(focalLocalPosition, localOffset);

            if (state == LevelCellState.Unloaded)
            {
                if (distSq <= _loadRadiusSq)
                {
                    StartLoadCell(i);
                }
            }
            else if (state == LevelCellState.Loaded)
            {
                if (distSq > _unloadRadiusSq)
                {
                    UnloadCell(i);
                }
            }
            else if (state == LevelCellState.Loading)
            {
                if (distSq > _unloadRadiusSq)
                {
                    lock (_stateLock)
                    {
                        if (_cells[i].State == LevelCellState.Loading)
                        {
                            _cells[i].PendingUnload = true;
                        }
                    }
                }
                else if (distSq <= _loadRadiusSq)
                {
                    lock (_stateLock)
                    {
                        if (_cells[i].State == LevelCellState.Loading)
                        {
                            _cells[i].PendingUnload = false;
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// Pumps world commands until current cell transitions finish. Use only with exclusive ownership of a stopped
    /// simulation, for example during startup. During play let <see cref="EntityWorld.BeginFrame"/> commit instead.
    /// </summary>
    /// <param name="cancellationToken">A token to observe while awaiting pending loads.</param>
    /// <returns>A task that completes when no cells remain in the <see cref="LevelCellState.Loading"/> state.</returns>
    public async Task FlushPendingLoadsAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
#pragma warning disable AIBOU088 // Startup-only pump owns the stopped simulation; CommitCommands acquires the exclusive mutation lane.
            _world.CommitCommands();
#pragma warning restore AIBOU088
            List<Task>? pending = null;
            lock (_stateLock)
            {
                for (int i = 0; i < _cells.Length; i++)
                {
                    Task? task = _cells[i].InFlightTask;
                    if (task is not null && !task.IsCompleted)
                    {
                        pending ??= [];
                        pending.Add(task);
                    }
                }
            }

            if (pending is null || pending.Count == 0)
            {
                return;
            }

            Task[] waits = new Task[pending.Count + 1];
            pending.CopyTo(waits, 0);
            waits[^1] = _world.WaitForCommandAsync(cancellationToken);
            await Task.WhenAny(waits).ConfigureAwait(true);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        List<string>? releaseUris = null;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            for (int i = 0; i < _cells.Length; i++)
            {
                if (!_cells[i].LevelReferenceHeld)
                {
                    continue;
                }

                _cells[i].LevelReferenceHeld = false;
                (releaseUris ??= []).Add(_cells[i].LevelUri);
            }
        }

        _disposeCts.Cancel();
        _disposeCts.Dispose();
        _world.OnReset -= OnWorldReset;
        if (releaseUris is not null)
        {
            foreach (string uri in releaseUris)
            {
                _levelLoader.ReleaseLevel(uri);
            }
        }
    }

    private void StartLoadCell(int index)
    {
        string levelUri;
        lock (_stateLock)
        {
            if (_disposed || _cells[index].State != LevelCellState.Unloaded)
            {
                return;
            }

            _cells[index].State = LevelCellState.Loading;
            _cells[index].PendingUnload = false;
            levelUri = _cells[index].LevelUri;
            Interlocked.Increment(ref _loadingCellCount);
            _cells[index].InFlightTask = LoadCellAsync(index, levelUri, _disposeCts.Token);
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background cell loads record LevelCellState.Failed instead of faulting unobserved tasks.")]
    private async Task LoadCellAsync(int index, string levelUri, CancellationToken cancellationToken)
    {
        bool levelReferenceAcquired = false;
        bool levelReferenceTransferred = false;
        bool retainLevelReference = false;
        try
        {
            bool shouldAbort;
            lock (_stateLock)
            {
                shouldAbort = _disposed || _cells[index].PendingUnload || cancellationToken.IsCancellationRequested;
                if (shouldAbort)
                {
                    _cells[index].State = LevelCellState.Unloaded;
                    _cells[index].PendingUnload = false;
                    _cells[index].InFlightTask = null;
                    Interlocked.Decrement(ref _loadingCellCount);
                    return;
                }
            }

            await _levelLoader.PrefetchLevelAsync(levelUri, cancellationToken).ConfigureAwait(false);
            levelReferenceAcquired = true;
            lock (_stateLock)
            {
                if (_disposed || _cells[index].PendingUnload || cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                _cells[index].LevelReferenceHeld = true;
                levelReferenceTransferred = true;
                levelReferenceAcquired = false;
            }

            LevelLoadPreparation preparation = await _levelLoader.PrepareStreamAsync(levelUri, cancellationToken).ConfigureAwait(false);
            var committed = new TaskCompletionSource<LevelInstance>(TaskCreationOptions.RunContinuationsAsynchronously);
            _world.EnqueueCommand(world =>
            {
                LevelInstance? preparedInstance = null;
                try
                {
                    lock (_stateLock)
                    {
                        if (_disposed || _cells[index].PendingUnload || cancellationToken.IsCancellationRequested)
                        {
                            committed.TrySetCanceled();
                            return;
                        }
                    }
                    LevelInstance instance = _levelLoader.CommitStream(world, preparation, cancellationToken);
                    preparedInstance = instance;

                    Vector3 localOffset;
                    LevelCellCoord coord;
                    lock (_stateLock)
                    {
                        if (_disposed || _cells[index].PendingUnload || cancellationToken.IsCancellationRequested)
                        {
                            DespawnInstanceEntities(instance);
                            _cells[index].State = LevelCellState.Unloaded;
                            _cells[index].PendingUnload = false;
                            _cells[index].InFlightTask = null;
                            Interlocked.Decrement(ref _loadingCellCount);
                            committed.TrySetCanceled();
                            return;
                        }

                        localOffset = _cells[index].LocalOffset;
                        coord = _cells[index].Coord;
                    }

                    if (localOffset != Vector3.Zero && world.HasTransforms3D)
                    {
                        foreach (KeyValuePair<string, EntityId> kvp in instance.Entities)
                        {
                            EntityId entityId = kvp.Value;
                            if (world.IsAlive(entityId) && world.Transforms.IsRoot(entityId))
                            {
                                world.Transforms.GetPositionRef(entityId.SlotIndex) += localOffset;
                                world.Transforms.MarkDirty(entityId.SlotIndex);
                            }
                        }
                        world.PropagateSpatial();
                    }

                    lock (_stateLock)
                    {
                        if (_disposed || _cells[index].PendingUnload || cancellationToken.IsCancellationRequested)
                        {
                            DespawnInstanceEntities(instance);
                            _cells[index].State = LevelCellState.Unloaded;
                            _cells[index].PendingUnload = false;
                            _cells[index].InFlightTask = null;
                            Interlocked.Decrement(ref _loadingCellCount);
                            committed.TrySetCanceled();
                            return;
                        }

                        _cells[index].Instance = instance;
                        _cells[index].State = LevelCellState.Loaded;
                        _cells[index].InFlightTask = null;
                        Interlocked.Decrement(ref _loadingCellCount);
                        Interlocked.Increment(ref _loadedCellCount);
                    }
                    _persistence?.OnCellLoaded(coord, instance, world);
                    committed.TrySetResult(instance);
                }
                catch (Exception ex)
                {
                    if (preparedInstance is not null)
                    {
                        DespawnInstanceEntities(preparedInstance);
                    }

                    lock (_stateLock)
                    {
                        if (_cells[index].State == LevelCellState.Loading)
                        {
                            _cells[index].State = LevelCellState.Failed;
                            _cells[index].PendingUnload = false;
                            _cells[index].InFlightTask = null;
                            Interlocked.Decrement(ref _loadingCellCount);
                        }
                        else if (_cells[index].State == LevelCellState.Loaded &&
                                 ReferenceEquals(_cells[index].Instance, preparedInstance))
                        {
                            _cells[index].Instance = null;
                            _cells[index].State = LevelCellState.Failed;
                            _cells[index].InFlightTask = null;
                            Interlocked.Decrement(ref _loadedCellCount);
                        }
                    }
                    committed.TrySetException(ex);
                }
            }, () =>
            {
                lock (_stateLock)
                {
                    if (_cells[index].State == LevelCellState.Loading)
                    {
                        _cells[index].State = LevelCellState.Unloaded;
                        _cells[index].PendingUnload = false;
                        _cells[index].InFlightTask = null;
                        Interlocked.Decrement(ref _loadingCellCount);
                    }
                }
                committed.TrySetCanceled();
            });
            await committed.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            retainLevelReference = true;
        }
        catch (OperationCanceledException)
        {
            lock (_stateLock)
            {
                if (_cells[index].State == LevelCellState.Loading)
                {
                    _cells[index].State = LevelCellState.Unloaded;
                    _cells[index].PendingUnload = false;
                    _cells[index].InFlightTask = null;
                    Interlocked.Decrement(ref _loadingCellCount);
                }
            }
        }
        catch (Exception)
        {
            lock (_stateLock)
            {
                if (_cells[index].State == LevelCellState.Loading)
                {
                    _cells[index].State = LevelCellState.Failed;
                    _cells[index].PendingUnload = false;
                    _cells[index].InFlightTask = null;
                    Interlocked.Decrement(ref _loadingCellCount);
                }
            }
        }
        finally
        {
            if (levelReferenceAcquired)
            {
                _levelLoader.ReleaseLevel(levelUri);
            }

            if (levelReferenceTransferred && !retainLevelReference)
            {
                ReleaseLevelReference(index);
            }
        }
    }

    private void UnloadCell(int index)
    {
        LevelInstance instance;
        LevelCellCoord coord;
        lock (_stateLock)
        {
            if (_cells[index].State != LevelCellState.Loaded || _cells[index].Instance is null)
            {
                return;
            }

            _cells[index].State = LevelCellState.Unloading;
            instance = _cells[index].Instance!;
            coord = _cells[index].Coord;
        }

        var retired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_stateLock)
        {
            _cells[index].InFlightTask = retired.Task;
        }
        try
        {
            _world.EnqueueCommand(world =>
            {
                try
                {
                    lock (_stateLock)
                    {
                        if (_cells[index].State != LevelCellState.Unloading ||
                            !ReferenceEquals(_cells[index].InFlightTask, retired.Task))
                        {
                            retired.TrySetCanceled();
                            return;
                        }
                    }

                    _persistence?.OnCellUnloading(coord, instance, world);
                    DespawnInstanceEntities(instance);
                    lock (_stateLock)
                    {
                        _cells[index].Instance = null;
                        _cells[index].InFlightTask = null;
                        _cells[index].State = LevelCellState.Unloaded;
                        Interlocked.Decrement(ref _loadedCellCount);
                    }
                    ReleaseLevelReference(index);
                    retired.TrySetResult();
                }
                catch (Exception ex)
                {
                    lock (_stateLock)
                    {
                        if (_cells[index].State == LevelCellState.Unloading &&
                            ReferenceEquals(_cells[index].InFlightTask, retired.Task))
                        {
                            _cells[index].State = LevelCellState.Loaded;
                            _cells[index].InFlightTask = null;
                        }
                    }
                    retired.TrySetException(ex);
                    throw;
                }
            }, () => DiscardUnload(index, retired));
        }
        catch
        {
            lock (_stateLock)
            {
                if (_cells[index].State == LevelCellState.Unloading &&
                    ReferenceEquals(_cells[index].InFlightTask, retired.Task))
                {
                    _cells[index].Instance = null;
                    _cells[index].InFlightTask = null;
                    _cells[index].State = LevelCellState.Unloaded;
                    Interlocked.Decrement(ref _loadedCellCount);
                }
            }
            instance.ReleaseResources();
            ReleaseLevelReference(index);
            retired.TrySetCanceled();
            throw;
        }
    }

    private void DespawnInstanceEntities(LevelInstance instance)
    {
        LevelLoader.Retire(_world, instance);
    }

    private void DiscardUnload(int index, TaskCompletionSource retired)
    {
        LevelInstance? instance = null;
        lock (_stateLock)
        {
            if (_cells[index].State == LevelCellState.Unloading &&
                ReferenceEquals(_cells[index].InFlightTask, retired.Task))
            {
                instance = _cells[index].Instance;
                _cells[index].Instance = null;
                _cells[index].InFlightTask = null;
                _cells[index].State = LevelCellState.Unloaded;
                Interlocked.Decrement(ref _loadedCellCount);
            }
        }
        instance?.ReleaseResources();
        ReleaseLevelReference(index);
        retired.TrySetCanceled();
    }

    private void OnWorldReset()
    {
        var retiredInstances = new List<LevelInstance>();
        var releaseUris = new List<string>();
        lock (_stateLock)
        {
            for (int i = 0; i < _cells.Length; i++)
            {
                if (_cells[i].State == LevelCellState.Loading)
                {
                    _cells[i].PendingUnload = true;
                }

                if (_cells[i].LevelReferenceHeld)
                {
                    _cells[i].LevelReferenceHeld = false;
                    releaseUris.Add(_cells[i].LevelUri);
                }

                if (_cells[i].State is not (LevelCellState.Loaded or LevelCellState.Unloading))
                {
                    continue;
                }

                if (_cells[i].Instance is { } instance)
                {
                    retiredInstances.Add(instance);
                }

                _cells[i].Instance = null;
                _cells[i].InFlightTask = null;
                _cells[i].PendingUnload = false;
                _cells[i].State = LevelCellState.Unloaded;
            }
            Interlocked.Exchange(ref _loadedCellCount, 0);
        }

        foreach (LevelInstance instance in retiredInstances)
        {
            instance.ReleaseResources();
        }

        foreach (string uri in releaseUris)
        {
            _levelLoader.ReleaseLevel(uri);
        }
    }

    private void ReleaseLevelReference(int index)
    {
        string? levelUri = null;
        lock (_stateLock)
        {
            if (_cells[index].LevelReferenceHeld)
            {
                _cells[index].LevelReferenceHeld = false;
                levelUri = _cells[index].LevelUri;
            }
        }

        if (levelUri is not null)
        {
            _levelLoader.ReleaseLevel(levelUri);
        }
    }
}
