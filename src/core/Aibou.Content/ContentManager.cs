using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Content.Materials;
using Aibou.Core.Hosting;
using Aibou.Core.Memory;
using Aibou.Core.Reload;

namespace Aibou.Content;

/// <summary>Loads and caches versioned assets, resolves provider/importer dependencies, queues GPU uploads, and applies reloads at frame boundaries.</summary>
public sealed class ContentManager : IContentManager, IEngineSubsystem
{
    private sealed class CacheReservation : IDisposable
    {
        private readonly MemoryBudgetTracker _budgets;
        private readonly long _bytes;
        private bool _reserved;
        private bool _committed;

        public CacheReservation(MemoryBudgetTracker budgets, long bytes)
        {
            _budgets = budgets;
            _bytes = bytes;
        }

        public void MarkReserved() => _reserved = true;

        public void RollBack()
        {
            if (_reserved && !_committed)
            {
                _reserved = false;
                _budgets.RecordRelease(MemoryDomain.AssetCache, _bytes);
            }
        }

        public void CommitAllocation(long bytes)
        {
            if (bytes > 0 && !_reserved)
            {
                _budgets.RecordAllocation(MemoryDomain.AssetCache, bytes);
            }

            _committed = true;
        }

        public void CommitDelta(long delta)
        {
            if (delta < 0)
            {
                _budgets.RecordRelease(MemoryDomain.AssetCache, -delta);
            }
            else if (delta > 0 && !_reserved)
            {
                _budgets.RecordAllocation(MemoryDomain.AssetCache, delta);
            }

            _committed = true;
        }

        public void Dispose() => RollBack();
    }

    private sealed class PendingReload
    {
        public AssetKind Kind { get; init; }
        public uint AssetId { get; init; }
        public long Sequence { get; init; }
        public string Uri { get; init; } = string.Empty;
        public AibouTexture? Texture { get; init; }
        public AibouMaterial? Material { get; init; }
        public MaterialFallbackParameters MaterialFallback { get; init; }
        public AibouMesh? Mesh { get; init; }
        public AibouModel? Model { get; init; }
        public AibouSkeleton? ModelSkeleton { get; init; }
        public AibouAnimationClip[] ModelClips { get; init; } = [];
        public (uint MeshId, AibouMesh Mesh)[]? ModelMeshUpdates { get; init; }
        public (uint MaterialId, AibouMaterial Material, MaterialFallbackParameters Fallback)[]? ModelMaterialUpdates { get; init; }
        public uint[]? ModelTextureIds { get; init; }
        public (uint Id, AibouTexture Texture)[]? ModelNewTextures { get; init; }
        public (uint Id, AibouMaterial Material, MaterialFallbackParameters Fallback)[]? ModelNewMaterials { get; init; }
        public (uint Id, AibouMesh Mesh)[]? ModelNewMeshes { get; init; }
    }

    private readonly ContentSystemOptions _options;
    private readonly MemoryBudgetTracker _budgets;
    private readonly ContentUriResolver _uriResolver = new();
    private readonly ContentLoadCoordinator _loadCoordinator = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly ContentAssetStore _assetStore = new();
    private readonly ContentInvalidationService _invalidations;
    private readonly HashSet<string> _customMaterialTemplates = new(StringComparer.OrdinalIgnoreCase);

    private ConcurrentDictionary<uint, AssetSlot<AibouModel>> _models => _assetStore.Models;
    private ConcurrentDictionary<uint, AssetSlot<AibouMesh>> _meshes => _assetStore.Meshes;
    private ConcurrentDictionary<uint, AssetSlot<AibouMaterial>> _materials => _assetStore.Materials;
    private ConcurrentDictionary<uint, MaterialFallbackParameters> _materialFallbacks => _assetStore.MaterialFallbacks;
    private ConcurrentDictionary<uint, AssetSlot<AibouTexture>> _textures => _assetStore.Textures;
    private ConcurrentDictionary<uint, AssetSlot<AibouSkeleton>> _skeletons => _assetStore.Skeletons;
    private ConcurrentDictionary<uint, AssetSlot<AibouAnimationClip>> _clips => _assetStore.Clips;
    // Provider paths can be case-sensitive even on Windows. Flights and caches must agree.
    private static readonly StringComparer UriComparer = StringComparer.Ordinal;
    private readonly ConcurrentDictionary<string, AssetHandle<AibouModel>> _uriCache = new(UriComparer);
    private readonly ConcurrentDictionary<string, AssetHandle<AibouMaterial>> _materialUriCache = new(UriComparer);
    private readonly ConcurrentDictionary<string, AssetHandle<AibouTexture>> _textureUriCache = new(UriComparer);
    private readonly ContentResidency _residency = new();
    private readonly ConcurrentDictionary<string, Lazy<Task<AssetHandle<AibouModel>>>> _modelFlights = new(UriComparer);
    private readonly ConcurrentDictionary<string, Lazy<Task<AssetHandle<AibouMaterial>>>> _materialFlights = new(UriComparer);
    private readonly ConcurrentDictionary<string, Lazy<Task<AssetHandle<AibouTexture>>>> _textureFlights = new(UriComparer);
    private readonly ContentLoadScheduler _loadScheduler;

    private readonly ContentDependencyTracker _dependencies = new();

    private readonly ConcurrentQueue<PendingReload> _pendingReloads = new();
    private readonly FixedRingQueue<GpuUploadTicket> _uploadQueue;
    private readonly object _uploadGate = new();
    private readonly Dictionary<(uint Id, AssetKind Kind), GpuUploadTicket> _overflowUploads = new();
    private readonly Dictionary<(uint Id, AssetKind Kind), GpuUploadTicket> _latestUploads = new();
    private readonly Dictionary<(uint Id, AssetKind Kind), long> _uploadSizes = new();
    private readonly Dictionary<(uint Id, AssetKind Kind), (uint Version, long Bytes)> _gpuResidency = new();
    private long _pendingUploadBytes;
    private long _gpuResidentBytes;
    private long _reloadSequence;
    private ulong _currentFrame;
    private long _loadRequests;
    private long _cacheHits;
    private long _sharedLoads;
    private long _cancelledWaiters;
    private long _failedLoads;
    private long _droppedUploads;
    private long _recoveredUploads;
    private long _evictedAssets;
    private long _evictedBytes;
    private long _cacheBudgetWarnings;
    private long _cacheBudgetRejections;
    private long _loadQueueWaitTicks;
    private long _loadQueueWaitCount;
    private int _disposed;

    /// <summary>Gets the stable identifier used to register and diagnose this subsystem.</summary>
    public string Name => "Aibou.Content";
    /// <summary>Gets the execution order.</summary>
    public int ExecutionOrder => -50;
    /// <summary>Gets the loaded model count.</summary>
    public int LoadedModelCount => _models.Count;
    /// <summary>Gets the number of pending GPU upload tickets.</summary>
    public int PendingUploadCount
    {
        get
        {
            lock (_uploadGate)
            {
                return _latestUploads.Count;
            }
        }
    }
    /// <summary>Gets the distinct CPU bytes represented by pending upload tickets.</summary>
    public long PendingUploadBytes
    {
        get
        {
            lock (_uploadGate)
            {
                return _pendingUploadBytes;
            }
        }
    }
    /// <summary>Gets GPU bytes reported by the upload consumer for currently resident content.</summary>
    public long GpuResidentBytes => Interlocked.Read(ref _gpuResidentBytes);
    /// <summary>Gets the number of load operations waiting for a decode slot.</summary>
    public int LoadQueueDepth => _loadScheduler.QueueDepth;
    /// <summary>Gets cumulative time that load operations have waited for a decode slot.</summary>
    public TimeSpan TotalLoadQueueWait => TimeSpan.FromTicks(Interlocked.Read(ref _loadQueueWaitTicks));
    /// <summary>Gets the number of load operations that completed or cancelled a queue wait.</summary>
    public long LoadQueueWaitCount => Interlocked.Read(ref _loadQueueWaitCount);
    /// <summary>Gets the number of load requests rejected because the bounded queue was full.</summary>
    public long LoadQueueSaturationCount => _loadScheduler.SaturationCount;
    /// <summary>Gets the tracked CPU asset-cache residency in bytes.</summary>
    public long CpuResidentBytes => _budgets.GetStats(MemoryDomain.AssetCache).CurrentBytes;
    /// <summary>Gets the number of tickets diverted to the recovery backlog because the ring was full.</summary>
    public long DroppedUploadCount => Interlocked.Read(ref _droppedUploads);
    /// <summary>Gets the number of overflow upload tickets recovered for later draining.</summary>
    public long RecoveredUploadCount => Interlocked.Read(ref _recoveredUploads);
    /// <summary>Gets the number of load requests, including cache hits and shared waiters.</summary>
    public long LoadRequestCount => Interlocked.Read(ref _loadRequests);
    /// <summary>Gets the number of load requests served from cache.</summary>
    public long CacheHitCount => Interlocked.Read(ref _cacheHits);
    /// <summary>Gets the number of requests joined to an existing load.</summary>
    public long SharedLoadCount => Interlocked.Read(ref _sharedLoads);
    /// <summary>Gets the number of cancelled load waiters.</summary>
    public long CancelledLoadWaiterCount => Interlocked.Read(ref _cancelledWaiters);
    /// <summary>Gets the number of failed loads.</summary>
    public long FailedLoadCount => Interlocked.Read(ref _failedLoads);
    /// <summary>Gets the number of evicted assets.</summary>
    public long EvictedAssetCount => Interlocked.Read(ref _evictedAssets);
    /// <summary>Gets the bytes reclaimed by eviction.</summary>
    public long EvictedBytes => Interlocked.Read(ref _evictedBytes);
    /// <summary>Gets the number of cache budget warning events.</summary>
    public long CacheBudgetWarningCount => Interlocked.Read(ref _cacheBudgetWarnings);
    /// <summary>Gets the number of cache insertions rejected by the configured budget policy.</summary>
    public long CacheBudgetRejectionCount => Interlocked.Read(ref _cacheBudgetRejections);
    /// <summary>Color quantization applied when textures are registered.</summary>
    public RetroTexturePolicy RetroTexturePolicy
    {
        get => _options.RetroTexturePolicy;
        set => _options.RetroTexturePolicy = value;
    }

    /// <summary>Initializes a new instance of <see cref="ContentManager"/>.</summary>
    public ContentManager(ContentSystemOptions options, MemoryBudgetTracker budgets)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(budgets);
        _options = options;
        _budgets = budgets;
        _invalidations = new ContentInvalidationService(_dependencies, _assetStore);
        if (options.MaxConcurrentLoads <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxConcurrentLoads must be positive.");
        }

        if (options.MaxQueuedLoads < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxQueuedLoads cannot be negative.");
        }

        if (options.MaxAssetBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxAssetBytes must be positive.");
        }

        if (!Enum.IsDefined(options.CacheBudgetPolicy))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "CacheBudgetPolicy is invalid.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(options.CacheBudgetBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(options.CacheHardLimitBytes);

        if (options.LoadTimeout.TotalMilliseconds is < 1 or > 4294967294)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "LoadTimeout must fit a cancellation timer and be at least one millisecond.");
        }

        if (options.UploadQueueCapacity <= 0 || (options.UploadQueueCapacity & (options.UploadQueueCapacity - 1)) != 0)
        {
            throw new ArgumentException("UploadQueueCapacity must be a positive power of two.", nameof(options));
        }

        _loadScheduler = new ContentLoadScheduler(options.MaxConcurrentLoads, options.MaxQueuedLoads, RecordLoadQueueWait);
        _uploadQueue = new FixedRingQueue<GpuUploadTicket>(options.UploadQueueCapacity);
        _budgets.TrySetPolicy(
            MemoryDomain.AssetCache,
            new MemoryBudgetPolicy(options.CacheBudgetBytes, options.CacheHardLimitBytes));
        _uriResolver.Register(new FileSystemContentProvider(options.ContentRoot));
        _uriResolver.Register(new GltfAssetImporter());
        _uriResolver.Register(new VrmAssetImporter());
        _uriResolver.Register(new VrmaAssetImporter());
        _uriResolver.Register(new PmxAssetImporter());
    }

    /// <summary>Registers provider.</summary>
    public void RegisterProvider(IContentProvider provider) => _uriResolver.Register(provider);
    /// <summary>Registers importer.</summary>
    public void RegisterImporter(IAssetImporter importer) => _uriResolver.Register(importer);

    /// <summary>
    /// Registers a custom shader template name so <see cref="LoadMaterialAsync(string, CancellationToken)"/> accepts it during validation.
    /// </summary>
    /// <param name="templateName">The shader template identifier.</param>
    public void RegisterMaterialTemplateName(string templateName)
    {
        if (!string.IsNullOrWhiteSpace(templateName))
        {
            _customMaterialTemplates.Add(templateName);
        }
    }

    /// <summary>Loads a material asynchronously and resolves its referenced dependencies.</summary>
    public Task<AssetHandle<AibouMaterial>> LoadMaterialAsync(string uri, CancellationToken cancellationToken = default)
        => LoadMaterialAsync(uri, ContentLoadPriority.Normal, cancellationToken);

    /// <inheritdoc />
    public Task<AssetHandle<AibouMaterial>> LoadMaterialAsync(string uri, ContentLoadPriority priority, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        string normalizedUri = NormalizeUri(uri);
        Interlocked.Increment(ref _loadRequests);
        ContentDiagnostics.Requests.Add(1, new KeyValuePair<string, object?>("kind", "material"));
        if (_materialUriCache.TryGetValue(normalizedUri, out var existing) && _materials.ContainsKey(existing.Id))
        {
            RecordCacheHit("material");
            _residency.Touch(existing.Id, _currentFrame);
            return Task.FromResult(existing);
        }

        return JoinLoadAsync(normalizedUri, "material", priority, _materialFlights, _materialUriCache, _materials, LoadMaterialCoreAsync, cancellationToken);
    }

    private async Task<AssetHandle<AibouMaterial>> LoadMaterialCoreAsync(string normalizedUri, ContentLoadPriority priority)
    {
        using CancellationTokenSource timeout = new(_options.LoadTimeout);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, _shutdown.Token);
        MaterialAssetDto? dto = await _loadScheduler.RunAsync(priority, async token =>
        {
            IContentProvider provider = _uriResolver.ResolveProvider(normalizedUri);
            await using Stream stream = await AssetReader.OpenAsync(provider, normalizedUri, _options.MaxAssetBytes, token).ConfigureAwait(false);
            return await ContentAssetDecoder.ReadMaterialAsync(stream, token).ConfigureAwait(false);
        }, linked.Token).ConfigureAwait(false);

        if (dto is null)
        {
            throw new InvalidDataException($"Material file '{normalizedUri}' deserialized to null.");
        }

        AibouMaterial material = ContentAssetDecoder.ValidateMaterial(dto, Path.GetFileNameWithoutExtension(normalizedUri), _customMaterialTemplates);
        if (dto.Textures is not null)
        {
            foreach (var (name, textureUri) in dto.Textures)
            {
                if (!string.IsNullOrWhiteSpace(textureUri))
                {
                    material.SetTexture(name, await LoadTextureRelativeAsync(normalizedUri, textureUri, linked.Token, priority).ConfigureAwait(false));
                }
            }
        }
        linked.Token.ThrowIfCancellationRequested();
        return RegisterMaterialForLoad(material, normalizedUri, linked.Token);
    }

    /// <summary>
    /// Loads and decodes a 2D texture image (PNG/JPEG/BMP/TGA) from the registered <see cref="IContentProvider"/> chain into an RGBA8 <see cref="AibouTexture"/>.
    /// </summary>
    public Task<AssetHandle<AibouTexture>> LoadTextureAsync(string uri, CancellationToken cancellationToken = default)
        => LoadTextureAsync(uri, ContentLoadPriority.Normal, cancellationToken);

    /// <inheritdoc />
    public Task<AssetHandle<AibouTexture>> LoadTextureAsync(string uri, ContentLoadPriority priority, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        string normalizedUri = NormalizeUri(uri);
        Interlocked.Increment(ref _loadRequests);
        ContentDiagnostics.Requests.Add(1, new KeyValuePair<string, object?>("kind", "texture"));
        if (_textureUriCache.TryGetValue(normalizedUri, out var existing) && _textures.ContainsKey(existing.Id))
        {
            RecordCacheHit("texture");
            _residency.Touch(existing.Id, _currentFrame);
            return Task.FromResult(existing);
        }
        return JoinLoadAsync(normalizedUri, "texture", priority, _textureFlights, _textureUriCache, _textures, LoadTextureCoreAsync, cancellationToken);
    }

    private async Task<AssetHandle<AibouTexture>> LoadTextureCoreAsync(string normalizedUri, ContentLoadPriority priority)
    {
        using CancellationTokenSource timeout = new(_options.LoadTimeout);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, _shutdown.Token);
        return await _loadScheduler.RunAsync(priority, async token =>
        {
            IContentProvider provider = _uriResolver.ResolveProvider(normalizedUri);
            await using Stream stream = await AssetReader.OpenAsync(provider, normalizedUri, _options.MaxAssetBytes, token).ConfigureAwait(false);
            AibouTexture tex = ContentAssetDecoder.DecodeTexture(stream, Path.GetFileName(normalizedUri));
            return RegisterTextureForLoad(tex, normalizedUri, token);
        }, linked.Token).ConfigureAwait(false);
    }

    private AssetHandle<AibouMaterial> RegisterMaterialForLoad(
        AibouMaterial material,
        string normalizedUri,
        CancellationToken cancellationToken)
    {
        lock (_residency.Gate)
        {
            ThrowIfDisposed();
            cancellationToken.ThrowIfCancellationRequested();
            long bytes = ContentAssetEstimator.Estimate(material);
            using CacheReservation reservation = PrepareCacheAllocation(bytes);
            uint id = _assetStore.NextId();
            var handle = new AssetHandle<AibouMaterial>(id);
            _materialFallbacks[id] = ComputeMaterialFallback(material);
            _materials[id] = new AssetSlot<AibouMaterial>(material, uri: normalizedUri);
            _residency.Touch(id, _currentFrame);
            RecordMaterialDependencies(id, material);
            _materialUriCache[normalizedUri] = handle;
            reservation.CommitAllocation(bytes);
            return handle;
        }
    }

    private AssetHandle<AibouTexture> RegisterTextureForLoad(
        AibouTexture texture,
        string normalizedUri,
        CancellationToken cancellationToken)
    {
        lock (_residency.Gate)
        {
            ThrowIfDisposed();
            cancellationToken.ThrowIfCancellationRequested();
            ApplyRetroTexturePolicy(texture);
            long bytes = texture.EstimatedBytes;
            using CacheReservation reservation = PrepareCacheAllocation(bytes);
            uint id = _assetStore.NextId();
            var handle = new AssetHandle<AibouTexture>(id);
            _textures[id] = new AssetSlot<AibouTexture>(texture, uri: normalizedUri);
            _residency.Touch(id, _currentFrame);
            _textureUriCache[normalizedUri] = handle;
            reservation.CommitAllocation(bytes);
            return handle;
        }
    }

    private Task<AssetHandle<AibouTexture>> LoadTextureRelativeAsync(
        string baseUri,
        string textureUri,
        CancellationToken cancellationToken,
        ContentLoadPriority priority = ContentLoadPriority.Normal)
    {
        string resolvedUri = ResolveRelativeUri(baseUri, textureUri);
        return LoadTextureAsync(resolvedUri, priority, cancellationToken);
    }

    private async Task<AssetHandle<T>> JoinLoadAsync<T>(
        string uri,
        string kind,
        ContentLoadPriority priority,
        ConcurrentDictionary<string, Lazy<Task<AssetHandle<T>>>> flights,
        ConcurrentDictionary<string, AssetHandle<T>> cache,
        ConcurrentDictionary<uint, AssetSlot<T>> slots,
        Func<string, ContentLoadPriority, Task<AssetHandle<T>>> load,
        CancellationToken cancellationToken)
    {
        return await _loadCoordinator.JoinAsync(uri, flights, cache, slots,
            key => LoadTrackedAsync(kind, key, () => load(key, priority)),
            () =>
            {
                RecordCacheHit(kind);
                if (cache.TryGetValue(uri, out var cachedHandle))
                {
                    _residency.Touch(cachedHandle.Id, _currentFrame);
                }
            },
            () =>
            {
                Interlocked.Increment(ref _sharedLoads);
                ContentDiagnostics.Shared.Add(1, new KeyValuePair<string, object?>("kind", kind));
            },
            () =>
            {
                Interlocked.Increment(ref _cancelledWaiters);
                ContentDiagnostics.Cancellations.Add(1, new KeyValuePair<string, object?>("kind", kind));
            },
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<AssetHandle<T>> LoadTrackedAsync<T>(string kind, string uri, Func<Task<AssetHandle<T>>> load)
    {
        long start = Stopwatch.GetTimestamp();
        using Activity? activity = ContentDiagnostics.ActivitySource.StartActivity("content.load");
        activity?.SetTag("asset.kind", kind);
        activity?.SetTag("asset.uri", uri);
        bool success = false;
        try
        {
            AssetHandle<T> handle = await load().ConfigureAwait(false);
            success = true;
            activity?.SetTag("asset.id", handle.Id);
            return handle;
        }
        catch (Exception ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            Interlocked.Increment(ref _failedLoads);
            ContentDiagnostics.Failures.Add(1, new KeyValuePair<string, object?>("kind", kind));
            throw;
        }
        finally
        {
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            ContentDiagnostics.LoadDuration.Record(elapsed, new KeyValuePair<string, object?>("kind", kind));
            ContentPipelineEventSource.Log.LoadCompleted(kind, uri, elapsed, success);
        }
    }

    private void RecordCacheHit(string kind)
    {
        Interlocked.Increment(ref _cacheHits);
        ContentDiagnostics.CacheHits.Add(1, new KeyValuePair<string, object?>("kind", kind));
        using Activity? activity = ContentDiagnostics.ActivitySource.StartActivity("content.cache.hit");
        activity?.SetTag("asset.kind", kind);
        activity?.SetTag("cache.hit", true);
    }

    private CacheReservation PrepareCacheAllocation(long bytes)
    {
        if (bytes <= 0)
        {
            return new CacheReservation(_budgets, bytes);
        }

        CacheReservation reservation = new(_budgets, bytes);
        var stats = _budgets.GetStats(MemoryDomain.AssetCache);
        long limit = EffectiveCacheLimit(stats);
        bool overBudget = ExceedsBudget(stats.CurrentBytes, bytes, limit);
        if (_options.CacheBudgetPolicy == ContentCacheBudgetPolicy.Evict && overBudget && limit > 0)
        {
            EvictUnusedLocked(RequiredBytes(stats.CurrentBytes, bytes, limit));
            stats = _budgets.GetStats(MemoryDomain.AssetCache);
            overBudget = ExceedsBudget(stats.CurrentBytes, bytes, limit);
        }

        if (stats.HardLimitBytes > 0)
        {
            bool reserved = _options.CacheBudgetPolicy == ContentCacheBudgetPolicy.Reject
                ? _budgets.TryReserve(MemoryDomain.AssetCache, bytes, allowOverBudget: false)
                : _budgets.TryReserveHard(MemoryDomain.AssetCache, bytes);
            if (reserved)
            {
                reservation.MarkReserved();
                if (_options.CacheBudgetPolicy == ContentCacheBudgetPolicy.Warn
                    && ExceedsBudget(stats.CurrentBytes, bytes, stats.AdvisoryBudgetBytes))
                {
                    try
                    {
                        WarnCacheBudget(stats.CurrentBytes, stats.AdvisoryBudgetBytes, bytes);
                    }
                    catch
                    {
                        reservation.RollBack();
                        throw;
                    }
                }

                return reservation;
            }

            RejectCacheBudget(stats.CurrentBytes, limit, bytes);
        }

        switch (_options.CacheBudgetPolicy)
        {
            case ContentCacheBudgetPolicy.Observe:
                return reservation;
            case ContentCacheBudgetPolicy.Warn:
                if (overBudget)
                {
                    WarnCacheBudget(stats.CurrentBytes, stats.BudgetBytes, bytes);
                }

                return reservation;
            case ContentCacheBudgetPolicy.Evict:
                if (overBudget)
                {
                    WarnCacheBudget(stats.CurrentBytes, limit, bytes);
                }
                return reservation;
            case ContentCacheBudgetPolicy.Reject:
                if (_budgets.TryReserve(MemoryDomain.AssetCache, bytes, allowOverBudget: false))
                {
                    reservation.MarkReserved();
                    return reservation;
                }

                RejectCacheBudget(stats.CurrentBytes, EffectiveCacheLimit(stats), bytes);
                return reservation;
            default:
                throw new InvalidOperationException("CacheBudgetPolicy is invalid.");
        }
    }

    private void RejectCacheBudget(long current, long budget, long requested)
    {
        Interlocked.Increment(ref _cacheBudgetRejections);
        ContentDiagnostics.CacheBudgetRejections.Add(1);
        ContentPipelineEventSource.Log.CacheBudgetRejected(current, budget, requested);
        throw new InvalidOperationException(
            $"Asset cache budget exceeded: current {current} bytes, budget {budget} bytes, requested {requested} bytes.");
    }

    private CacheReservation PrepareCacheDelta(long delta)
    {
        if (delta <= 0)
        {
            return new CacheReservation(_budgets, delta);
        }

        return PrepareCacheAllocation(delta);
    }

    private static bool ExceedsBudget(long current, long requested, long budget) =>
        budget > 0 && (current > budget || requested > budget - current);

    private static long EffectiveCacheLimit(MemoryDomainStats stats)
    {
        if (stats.AdvisoryBudgetBytes == 0)
        {
            return stats.HardLimitBytes;
        }

        if (stats.HardLimitBytes == 0)
        {
            return stats.AdvisoryBudgetBytes;
        }

        return Math.Min(stats.AdvisoryBudgetBytes, stats.HardLimitBytes);
    }

    private static long RequiredBytes(long current, long requested, long budget)
    {
        long alreadyOver = Math.Max(0, current - budget);
        long available = Math.Max(0, budget - current);
        long requestedOver = Math.Max(0, requested - available);
        return alreadyOver > long.MaxValue - requestedOver ? long.MaxValue : alreadyOver + requestedOver;
    }

    private void WarnCacheBudget(long current, long budget, long requested)
    {
        Interlocked.Increment(ref _cacheBudgetWarnings);
        ContentDiagnostics.CacheBudgetWarnings.Add(1);
        ContentPipelineEventSource.Log.CacheBudgetWarning(current, budget, requested);
    }

    private void RecordLoadQueueWait(TimeSpan elapsed)
    {
        Interlocked.Add(ref _loadQueueWaitTicks, elapsed.Ticks);
        Interlocked.Increment(ref _loadQueueWaitCount);
        ContentDiagnostics.LoadQueueWaitDuration.Record(elapsed.TotalMilliseconds);
    }

    private static string NormalizeUri(string uri) => ContentUriResolver.Normalize(uri);
    private static string ResolveRelativeUri(string baseUri, string relativeUri) => ContentUriResolver.ResolveRelative(baseUri, relativeUri);

    /// <summary>Registers the host's content providers and importers in registration order.</summary>
    public void Initialize(IAibouServiceProvider services)
    {
        foreach (var p in services.GetServices<IContentProvider>())
        {
            RegisterProvider(p);
        }

        foreach (var imp in services.GetServices<IAssetImporter>())
        {
            RegisterImporter(imp);
        }
    }

    /// <summary>Advances this subsystem for the current frame.</summary>
    public void Tick(FrameContext context)
    {
        _currentFrame = context.FrameIndex;
        if (HotReloadFeature.IsSupported)
        {
            CommitReloads();
        }
    }

    /// <summary>Cancels outstanding loads and releases the manager's cache and queue storage.</summary>
    public void Shutdown() => Dispose();

    /// <summary>Loads a model asynchronously and resolves its referenced dependencies.</summary>
    public Task<AssetHandle<AibouModel>> LoadModelAsync(string uri, CancellationToken cancellationToken = default)
        => LoadModelAsync(uri, ContentLoadPriority.Normal, cancellationToken);

    /// <inheritdoc />
    public Task<AssetHandle<AibouModel>> LoadModelAsync(string uri, ContentLoadPriority priority, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        string normalizedUri = NormalizeUri(uri);
        Interlocked.Increment(ref _loadRequests);
        ContentDiagnostics.Requests.Add(1, new KeyValuePair<string, object?>("kind", "model"));
        if (_uriCache.TryGetValue(normalizedUri, out var existing) && _models.ContainsKey(existing.Id))
        {
            RecordCacheHit("model");
            _residency.Touch(existing.Id, _currentFrame);
            return Task.FromResult(existing);
        }
        return JoinLoadAsync(normalizedUri, "model", priority, _modelFlights, _uriCache, _models, LoadModelCoreAsync, cancellationToken);
    }

    private async Task<AssetHandle<AibouModel>> LoadModelCoreAsync(string normalizedUri, ContentLoadPriority priority)
    {
        using CancellationTokenSource timeout = new(_options.LoadTimeout);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, _shutdown.Token);
        AibouModelPackage pkg = await _loadScheduler.RunAsync(priority, async token =>
        {
            IContentProvider provider = _uriResolver.ResolveProvider(normalizedUri);
            IAssetImporter? importer = Path.GetExtension(normalizedUri).Equals(".aiboubin", StringComparison.OrdinalIgnoreCase)
                ? null
                : _uriResolver.ResolveImporter(normalizedUri);
            await using Stream stream = await AssetReader.OpenAsync(provider, normalizedUri, _options.MaxAssetBytes, token).ConfigureAwait(false);
            string source = importer is PmxAssetImporter && provider is FileSystemContentProvider files
                ? files.ResolvePath(normalizedUri) : normalizedUri;
            return await ContentAssetDecoder.ImportModelAsync(importer, source, stream, token).ConfigureAwait(false);
        }, linked.Token).ConfigureAwait(false);
        linked.Token.ThrowIfCancellationRequested();

        var texHandles = new AssetHandle<AibouTexture>[pkg.Textures.Count];
        for (int i = 0; i < pkg.Textures.Count; i++)
        {
            ApplyRetroTexturePolicy(pkg.Textures[i]);
            texHandles[i] = new AssetHandle<AibouTexture>(_assetStore.NextId());
        }

        var matHandles = new AssetHandle<AibouMaterial>[pkg.Materials.Count];
        for (int i = 0; i < pkg.Materials.Count; i++)
        {
            if (i < pkg.MaterialTextureIndices.Count)
            {
                foreach (var (name, index) in pkg.MaterialTextureIndices[i])
                {
                    if ((uint)index < (uint)texHandles.Length)
                    {
                        pkg.Materials[i].SetTexture(name, texHandles[index]);
                    }
                }
            }
            matHandles[i] = new AssetHandle<AibouMaterial>(_assetStore.NextId());
        }

        var meshHandles = new AssetHandle<AibouMesh>[pkg.Meshes.Count];
        var primitives = new ModelPrimitiveBinding[pkg.Meshes.Count];
        for (int i = 0; i < pkg.Meshes.Count; i++)
        {
            meshHandles[i] = new AssetHandle<AibouMesh>(_assetStore.NextId());

            int matIdx = i < pkg.MeshMaterialIndices.Count ? pkg.MeshMaterialIndices[i] : 0;
            if (matIdx < 0 || matIdx >= matHandles.Length)
            {
                matIdx = 0;
            }

            primitives[i] = new ModelPrimitiveBinding(meshHandles[i], matHandles[matIdx]);
        }

        AssetHandle<AibouSkeleton> skelHandle = AssetHandle<AibouSkeleton>.Invalid;
        if (pkg.Skeleton is not null)
        {
            skelHandle = new AssetHandle<AibouSkeleton>(_assetStore.NextId());
        }

        var animHandles = new AssetHandle<AibouAnimationClip>[pkg.Animations.Count];
        for (int i = 0; i < pkg.Animations.Count; i++)
        {
            animHandles[i] = new AssetHandle<AibouAnimationClip>(_assetStore.NextId());
        }

        uint modelId = _assetStore.NextId();
        var model = new AibouModel
        {
            Name = pkg.Name,
            SourceUri = normalizedUri,
            Meshes = meshHandles,
            Materials = matHandles,
            Primitives = primitives,
            Nodes = pkg.Nodes.ToArray(),
            Bounds = pkg.ComputeBounds(),
            Skeleton = skelHandle,
            Animations = animHandles,
            Avatar = pkg.Avatar
        };

        AssetHandle<AibouModel> handle = new(modelId);
        long bytes = pkg.Textures.Sum(asset => asset.EstimatedBytes) +
            pkg.Materials.Sum(ContentAssetEstimator.Estimate) +
            pkg.Meshes.Sum(asset => asset.EstimatedCpuBytes) +
            (pkg.Skeleton is null ? 0 : ContentAssetEstimator.Estimate(pkg.Skeleton)) +
            pkg.Animations.Sum(ContentAssetEstimator.Estimate) +
            ContentAssetEstimator.Estimate(model);
        lock (_residency.Gate)
        {
            ThrowIfDisposed();
            linked.Token.ThrowIfCancellationRequested();
            using CacheReservation reservation = PrepareCacheAllocation(bytes);
            for (int i = 0; i < pkg.Textures.Count; i++)
            {
                uint id = texHandles[i].Id;
                _textures[id] = new AssetSlot<AibouTexture>(pkg.Textures[i]);
                _residency.Touch(id, _currentFrame);
            }
            for (int i = 0; i < pkg.Materials.Count; i++)
            {
                uint id = matHandles[i].Id;
                _materialFallbacks[id] = ComputeMaterialFallback(pkg.Materials[i]);
                _materials[id] = new AssetSlot<AibouMaterial>(pkg.Materials[i]);
                _residency.Touch(id, _currentFrame);
                RecordMaterialDependencies(id, pkg.Materials[i]);
            }
            for (int i = 0; i < pkg.Meshes.Count; i++)
            {
                uint id = meshHandles[i].Id;
                _meshes[id] = new AssetSlot<AibouMesh>(pkg.Meshes[i]);
                _residency.Touch(id, _currentFrame);
                QueueUpload(new GpuUploadTicket(id, AssetKind.Mesh, 1u));
            }
            if (pkg.Skeleton is not null)
            {
                _skeletons[skelHandle.Id] = new AssetSlot<AibouSkeleton>(pkg.Skeleton);
                _residency.Touch(skelHandle.Id, _currentFrame);
            }
            for (int i = 0; i < pkg.Animations.Count; i++)
            {
                _clips[animHandles[i].Id] = new AssetSlot<AibouAnimationClip>(pkg.Animations[i]);
                _residency.Touch(animHandles[i].Id, _currentFrame);
            }
            _models[modelId] = new AssetSlot<AibouModel>(model, uri: normalizedUri);
            _residency.Touch(modelId, _currentFrame);
            _uriCache[normalizedUri] = handle;
            RecordModelDependencies(modelId, meshHandles, matHandles, texHandles);
            reservation.CommitAllocation(bytes);
        }

        return handle;
    }

    /// <inheritdoc />
    public async Task<bool> ReloadAsync(string uri, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        if (!HotReloadFeature.IsSupported)
        {
            return false;
        }

        string normalizedUri = NormalizeUri(uri);
        if (!_textureUriCache.ContainsKey(normalizedUri) &&
            !_materialUriCache.ContainsKey(normalizedUri) &&
            !_uriCache.ContainsKey(normalizedUri))
        {
            return false;
        }

        IContentProvider? provider = _uriResolver.FindProvider(normalizedUri);
        if (provider is null)
        {
            return false;
        }

        await using Stream stream = await AssetReader.OpenAsync(provider, uri, _options.MaxAssetBytes, cancellationToken).ConfigureAwait(false);
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
        return await ReloadFromBytesAsync(uri, ms.GetBuffer().AsMemory(0, (int)ms.Length), cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> ReloadFromBytesAsync(string uri, ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        if (!HotReloadFeature.IsSupported)
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (data.Length > _options.MaxAssetBytes)
        {
            throw new InvalidDataException($"Asset '{uri}' exceeds the configured {_options.MaxAssetBytes} byte limit.");
        }

        string normalizedUri = NormalizeUri(uri);
        long sequence = Interlocked.Increment(ref _reloadSequence);

        if (_textureUriCache.TryGetValue(normalizedUri, out var texHandle) && _textures.ContainsKey(texHandle.Id))
        {
            AibouTexture tex = ContentAssetDecoder.DecodeTexture(data, Path.GetFileName(normalizedUri));
            ApplyRetroTexturePolicy(tex);
            QueueReload(new PendingReload
            {
                Kind = AssetKind.Texture,
                AssetId = texHandle.Id,
                Sequence = sequence,
                Uri = normalizedUri,
                Texture = tex
            }, cancellationToken);
            return true;
        }

        if (_materialUriCache.TryGetValue(normalizedUri, out var matHandle) && _materials.ContainsKey(matHandle.Id))
        {
            MaterialAssetDto? dto = ContentAssetDecoder.ReadMaterial(data);
            if (dto is null)
            {
                throw new InvalidDataException($"Material file '{uri}' deserialized to null.");
            }

            AibouMaterial material = ContentAssetDecoder.ValidateMaterial(dto, Path.GetFileNameWithoutExtension(normalizedUri), _customMaterialTemplates);

            if (dto.Textures is not null)
            {
                foreach (var (name, textureUri) in dto.Textures)
                {
                    if (!string.IsNullOrWhiteSpace(textureUri))
                    {
                        material.SetTexture(name, await LoadTextureRelativeAsync(normalizedUri, textureUri, cancellationToken).ConfigureAwait(false));
                    }
                }
            }

            QueueReload(new PendingReload
            {
                Kind = AssetKind.Material,
                AssetId = matHandle.Id,
                Sequence = sequence,
                Uri = normalizedUri,
                Material = material,
                MaterialFallback = ComputeMaterialFallback(material)
            }, cancellationToken);
            return true;
        }

        if (_uriCache.TryGetValue(normalizedUri, out var modelHandle) &&
            _models.TryGetValue(modelHandle.Id, out var existingModelSlot))
        {
            IAssetImporter? importer = Path.GetExtension(normalizedUri).Equals(".aiboubin", StringComparison.OrdinalIgnoreCase)
                ? null
                : _uriResolver.FindImporter(normalizedUri);

            using MemoryStream ms = ContentAssetDecoder.CreateReadOnlyMemoryStream(data);
            string source = importer is PmxAssetImporter && _uriResolver.FindProvider(normalizedUri) is FileSystemContentProvider files
                ? files.ResolvePath(normalizedUri) : normalizedUri;
            AibouModelPackage pkg = await ContentAssetDecoder.ImportModelAsync(importer, source, ms, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            AibouModel existingModel = existingModelSlot.Asset;

            var texHandles = new AssetHandle<AibouTexture>[pkg.Textures.Count];
            var texIds = new uint[pkg.Textures.Count];
            var newTextures = new (uint Id, AibouTexture Texture)[pkg.Textures.Count];
            for (int i = 0; i < pkg.Textures.Count; i++)
            {
                ApplyRetroTexturePolicy(pkg.Textures[i]);
                uint id = _assetStore.NextId();
                texHandles[i] = new AssetHandle<AibouTexture>(id);
                texIds[i] = texHandles[i].Id;
                newTextures[i] = (id, pkg.Textures[i]);
            }

            var matHandles = new AssetHandle<AibouMaterial>[pkg.Materials.Count];
            var matUpdates = new List<(uint MaterialId, AibouMaterial Material, MaterialFallbackParameters Fallback)>();
            var newMaterials = new List<(uint Id, AibouMaterial Material, MaterialFallbackParameters Fallback)>();
            for (int i = 0; i < pkg.Materials.Count; i++)
            {
                if (i < pkg.MaterialTextureIndices.Count)
                {
                    foreach (var (name, index) in pkg.MaterialTextureIndices[i])
                    {
                        if ((uint)index < (uint)texHandles.Length)
                        {
                            pkg.Materials[i].SetTexture(name, texHandles[index]);
                        }
                    }
                }

                if (i < existingModel.Materials.Length && _materials.ContainsKey(existingModel.Materials[i].Id))
                {
                    matHandles[i] = existingModel.Materials[i];
                    matUpdates.Add((matHandles[i].Id, pkg.Materials[i], ComputeMaterialFallback(pkg.Materials[i])));
                }
                else
                {
                    uint id = _assetStore.NextId();
                    matHandles[i] = new AssetHandle<AibouMaterial>(id);
                    newMaterials.Add((id, pkg.Materials[i], ComputeMaterialFallback(pkg.Materials[i])));
                }
            }

            var meshHandles = new AssetHandle<AibouMesh>[pkg.Meshes.Count];
            var meshUpdates = new List<(uint MeshId, AibouMesh Mesh)>();
            var newMeshes = new List<(uint Id, AibouMesh Mesh)>();
            var primitives = new ModelPrimitiveBinding[pkg.Meshes.Count];
            for (int i = 0; i < pkg.Meshes.Count; i++)
            {
                if (i < existingModel.Meshes.Length && _meshes.ContainsKey(existingModel.Meshes[i].Id))
                {
                    meshHandles[i] = existingModel.Meshes[i];
                    meshUpdates.Add((meshHandles[i].Id, pkg.Meshes[i]));
                }
                else
                {
                    uint id = _assetStore.NextId();
                    meshHandles[i] = new AssetHandle<AibouMesh>(id);
                    newMeshes.Add((id, pkg.Meshes[i]));
                }

                int matIdx = i < pkg.MeshMaterialIndices.Count ? pkg.MeshMaterialIndices[i] : 0;
                if (matIdx < 0 || matIdx >= matHandles.Length)
                {
                    matIdx = 0;
                }

                primitives[i] = new ModelPrimitiveBinding(meshHandles[i], matHandles[matIdx]);
            }

            // Avatar joint bindings and animation channels are resolved against this exact skeleton.
            var skeleton = pkg.Skeleton is null ? AssetHandle<AibouSkeleton>.Invalid
                : existingModel.Skeleton.IsValid ? existingModel.Skeleton : new AssetHandle<AibouSkeleton>(_assetStore.NextId());
            var clips = new AssetHandle<AibouAnimationClip>[pkg.Animations.Count];
            for (int i = 0; i < clips.Length; i++)
            {
                clips[i] = i < existingModel.Animations.Length
                    ? existingModel.Animations[i] : new AssetHandle<AibouAnimationClip>(_assetStore.NextId());
            }
            var newModel = new AibouModel
            {
                Name = pkg.Name,
                SourceUri = normalizedUri,
                Meshes = meshHandles,
                Materials = matHandles,
                Primitives = primitives,
                Nodes = pkg.Nodes.ToArray(),
                Bounds = pkg.ComputeBounds(),
                Skeleton = skeleton,
                Animations = clips,
                Avatar = pkg.Avatar
            };

            QueueReload(new PendingReload
            {
                Kind = AssetKind.Model,
                AssetId = modelHandle.Id,
                Sequence = sequence,
                Uri = normalizedUri,
                Model = newModel,
                ModelSkeleton = pkg.Skeleton,
                ModelClips = pkg.Animations.ToArray(),
                ModelMeshUpdates = meshUpdates.Count > 0 ? meshUpdates.ToArray() : null,
                ModelMaterialUpdates = matUpdates.Count > 0 ? matUpdates.ToArray() : null,
                ModelTextureIds = texIds,
                ModelNewTextures = newTextures,
                ModelNewMaterials = newMaterials.Count > 0 ? newMaterials.ToArray() : null,
                ModelNewMeshes = newMeshes.Count > 0 ? newMeshes.ToArray() : null
            }, cancellationToken);
            return true;
        }

        return false;
    }

    private void QueueReload(PendingReload reload, CancellationToken cancellationToken)
    {
        lock (_residency.Gate)
        {
            ThrowIfDisposed();
            cancellationToken.ThrowIfCancellationRequested();
            _pendingReloads.Enqueue(reload);
        }
    }

    private bool TryGetReloadBudgetDelta(PendingReload pending, out long delta)
    {
        delta = 0;
        switch (pending.Kind)
        {
            case AssetKind.Texture:
                if (pending.Texture is null || !_textures.TryGetValue(pending.AssetId, out var texture) ||
                    pending.Sequence <= texture.LastReloadSequence)
                {
                    return false;
                }

                delta = pending.Texture.EstimatedBytes - texture.Asset.EstimatedBytes;
                return true;
            case AssetKind.Material:
                if (pending.Material is null || !_materials.TryGetValue(pending.AssetId, out var material) ||
                    pending.Sequence <= material.LastReloadSequence)
                {
                    return false;
                }

                delta = ContentAssetEstimator.Estimate(pending.Material) - ContentAssetEstimator.Estimate(material.Asset);
                return true;
            case AssetKind.Mesh:
                if (pending.Mesh is null || !_meshes.TryGetValue(pending.AssetId, out var mesh) ||
                    pending.Sequence <= mesh.LastReloadSequence)
                {
                    return false;
                }

                delta = pending.Mesh.EstimatedCpuBytes - mesh.Asset.EstimatedCpuBytes;
                return true;
            case AssetKind.Model:
                if (pending.Model is null || !_models.TryGetValue(pending.AssetId, out var model) ||
                    pending.Sequence <= model.LastReloadSequence)
                {
                    return false;
                }

                delta = ContentAssetEstimator.Estimate(pending.Model) - ContentAssetEstimator.Estimate(model.Asset);
                if (pending.ModelSkeleton is not null)
                {
                    delta += ContentAssetEstimator.Estimate(pending.ModelSkeleton);
                    if (_skeletons.TryGetValue(pending.Model.Skeleton.Id, out var oldSkeleton))
                    {
                        delta -= ContentAssetEstimator.Estimate(oldSkeleton.Asset);
                    }
                }
                for (int i = 0; i < pending.ModelClips.Length; i++)
                {
                    delta += ContentAssetEstimator.Estimate(pending.ModelClips[i]);
                    if (_clips.TryGetValue(pending.Model.Animations[i].Id, out var oldClip))
                    {
                        delta -= ContentAssetEstimator.Estimate(oldClip.Asset);
                    }
                }
                if (pending.ModelNewTextures is not null)
                {
                    foreach (var (_, asset) in pending.ModelNewTextures)
                    {
                        delta += asset.EstimatedBytes;
                    }
                }

                if (pending.ModelNewMaterials is not null)
                {
                    foreach (var (_, asset, _) in pending.ModelNewMaterials)
                    {
                        delta += ContentAssetEstimator.Estimate(asset);
                    }
                }

                if (pending.ModelNewMeshes is not null)
                {
                    foreach (var (_, asset) in pending.ModelNewMeshes)
                    {
                        delta += asset.EstimatedCpuBytes;
                    }
                }

                if (pending.ModelMeshUpdates is not null)
                {
                    foreach (var (id, asset) in pending.ModelMeshUpdates)
                    {
                        if (_meshes.TryGetValue(id, out var slot) && pending.Sequence > slot.LastReloadSequence)
                        {
                            delta += asset.EstimatedCpuBytes - slot.Asset.EstimatedCpuBytes;
                        }
                    }
                }

                if (pending.ModelMaterialUpdates is not null)
                {
                    foreach (var (id, asset, _) in pending.ModelMaterialUpdates)
                    {
                        if (_materials.TryGetValue(id, out var slot) && pending.Sequence > slot.LastReloadSequence)
                        {
                            delta += ContentAssetEstimator.Estimate(asset) - ContentAssetEstimator.Estimate(slot.Asset);
                        }
                    }
                }

                return true;
            default:
                return false;
        }
    }

    /// <inheritdoc />
    public int CommitReloads(Action<AssetChange>? onChange = null)
    {
        List<AssetChange>? changes;
        int committed;
        lock (_residency.Gate)
        {
            if (_pendingReloads.IsEmpty)
            {
                return 0;
            }

            changes = onChange is null ? null : [];
            committed = CommitReloadsLocked(changes is null ? null : changes.Add);
        }
        if (changes is not null)
        {
            foreach (AssetChange change in changes)
            {
                onChange!(change);
            }
        }

        return committed;
    }

    private int CommitReloadsLocked(Action<AssetChange>? onChange)
    {
        var queued = new List<PendingReload>();
        while (_pendingReloads.TryDequeue(out var pending))
        {
            queued.Add(pending);
        }

        var latest = new Dictionary<(AssetKind Kind, uint Id), PendingReload>();
        foreach (PendingReload pending in queued)
        {
            var key = (pending.Kind, pending.AssetId);
            if (!latest.TryGetValue(key, out var current) || pending.Sequence > current.Sequence)
            {
                latest[key] = pending;
            }
        }

        var batch = latest.Values
            .Select(pending => (Pending: pending, IsValid: TryGetReloadBudgetDelta(pending, out long delta), Delta: delta))
            .Where(item => item.IsValid)
            .OrderBy(item => item.Pending.Sequence)
            .ToArray();
        if (batch.Length == 0)
        {
            return 0;
        }

        long totalDelta = batch.Sum(item => item.Delta);
        uint[] pinnedIds = batch.Select(item => item.Pending.AssetId).Distinct().ToArray();
        foreach (uint id in pinnedIds)
        {
            _residency.Retain(id);
        }

        CacheReservation reservation;
        try
        {
            reservation = PrepareCacheDelta(totalDelta);
        }
        catch
        {
            foreach (PendingReload pending in queued)
            {
                _pendingReloads.Enqueue(pending);
            }

            throw;
        }
        finally
        {
            foreach (uint id in pinnedIds)
            {
                _residency.Release(id);
            }
        }

        using CacheReservation ownedReservation = reservation;
        int committed = 0;
        HashSet<uint>? notifiedMaterials = null;
        HashSet<uint>? notifiedModels = null;

        foreach (var item in batch)
        {
            PendingReload pending = item.Pending;

            switch (pending.Kind)
            {
                case AssetKind.Texture:
                    if (pending.Texture is not null && _textures.TryGetValue(pending.AssetId, out var texSlot))
                    {
                        if (pending.Sequence <= texSlot.LastReloadSequence)
                        {
                            continue;
                        }

                        texSlot.LastReloadSequence = pending.Sequence;
                        texSlot.Asset = pending.Texture;
                        uint newVersion = ++texSlot.Version;

                        committed++;

                        if (onChange is not null)
                        {
                            onChange(new AssetChange(AssetKind.Texture, pending.AssetId, newVersion, pending.Uri));
                            _invalidations.NotifyTextureDependents(pending.AssetId, onChange, ref notifiedMaterials, ref notifiedModels);
                        }
                    }
                    break;

                case AssetKind.Material:
                    if (pending.Material is not null && _materials.TryGetValue(pending.AssetId, out var matSlot))
                    {
                        if (pending.Sequence <= matSlot.LastReloadSequence)
                        {
                            continue;
                        }

                        matSlot.LastReloadSequence = pending.Sequence;
                        matSlot.Asset = pending.Material;
                        _materialFallbacks[pending.AssetId] = pending.MaterialFallback;
                        uint newVersion = ++matSlot.Version;

                        RecordMaterialDependencies(pending.AssetId, pending.Material);

                        committed++;

                        if (onChange is not null)
                        {
                            onChange(new AssetChange(AssetKind.Material, pending.AssetId, newVersion, pending.Uri));
                            _invalidations.NotifyMaterialDependents(pending.AssetId, onChange, ref notifiedModels);
                        }
                    }
                    break;

                case AssetKind.Mesh:
                    if (pending.Mesh is not null && _meshes.TryGetValue(pending.AssetId, out var meshSlot))
                    {
                        if (pending.Sequence <= meshSlot.LastReloadSequence)
                        {
                            continue;
                        }

                        meshSlot.LastReloadSequence = pending.Sequence;
                        meshSlot.Asset = pending.Mesh;
                        uint newVersion = ++meshSlot.Version;

                        QueueUpload(new GpuUploadTicket(pending.AssetId, AssetKind.Mesh, newVersion));
                        committed++;

                        if (onChange is not null)
                        {
                            onChange(new AssetChange(AssetKind.Mesh, pending.AssetId, newVersion, pending.Uri));
                            _invalidations.NotifyMeshDependents(pending.AssetId, onChange, ref notifiedModels);
                        }
                    }
                    break;

                case AssetKind.Model:
                    if (pending.Model is not null && _models.TryGetValue(pending.AssetId, out var modelSlot))
                    {
                        if (pending.Sequence <= modelSlot.LastReloadSequence)
                        {
                            continue;
                        }

                        modelSlot.LastReloadSequence = pending.Sequence;

                        if (pending.ModelSkeleton is not null)
                        {
                            uint id = pending.Model.Skeleton.Id;
                            uint version = _skeletons.TryGetValue(id, out var previous) ? previous.Version + 1 : 1;
                            _skeletons[id] = new AssetSlot<AibouSkeleton>(pending.ModelSkeleton, version: version);
                            _residency.Touch(id, _currentFrame);
                        }
                        for (int i = 0; i < pending.ModelClips.Length; i++)
                        {
                            uint id = pending.Model.Animations[i].Id;
                            uint version = _clips.TryGetValue(id, out var previous) ? previous.Version + 1 : 1;
                            _clips[id] = new AssetSlot<AibouAnimationClip>(pending.ModelClips[i], version: version);
                            _residency.Touch(id, _currentFrame);
                        }

                        if (pending.ModelNewTextures is not null)
                        {
                            foreach (var (id, texture) in pending.ModelNewTextures)
                            {
                                _textures[id] = new AssetSlot<AibouTexture>(texture);
                                _residency.Touch(id, _currentFrame);
                            }
                        }
                        if (pending.ModelNewMaterials is not null)
                        {
                            foreach (var (id, material, fallback) in pending.ModelNewMaterials)
                            {
                                _materialFallbacks[id] = fallback;
                                _materials[id] = new AssetSlot<AibouMaterial>(material);
                                _residency.Touch(id, _currentFrame);
                                RecordMaterialDependencies(id, material);
                            }
                        }
                        if (pending.ModelNewMeshes is not null)
                        {
                            foreach (var (id, mesh) in pending.ModelNewMeshes)
                            {
                                _meshes[id] = new AssetSlot<AibouMesh>(mesh);
                                _residency.Touch(id, _currentFrame);
                                QueueUpload(new GpuUploadTicket(id, AssetKind.Mesh, 1u));
                            }
                        }

                        if (pending.ModelMeshUpdates is not null)
                        {
                            for (int i = 0; i < pending.ModelMeshUpdates.Length; i++)
                            {
                                var (meshId, newMesh) = pending.ModelMeshUpdates[i];
                                if (_meshes.TryGetValue(meshId, out var subMeshSlot) &&
                                    pending.Sequence > subMeshSlot.LastReloadSequence)
                                {
                                    subMeshSlot.LastReloadSequence = pending.Sequence;
                                    subMeshSlot.Asset = newMesh;
                                    uint meshVer = ++subMeshSlot.Version;
                                    QueueUpload(new GpuUploadTicket(meshId, AssetKind.Mesh, meshVer));
                                    onChange?.Invoke(new AssetChange(AssetKind.Mesh, meshId, meshVer, subMeshSlot.Uri));
                                }
                            }
                        }

                        if (pending.ModelMaterialUpdates is not null)
                        {
                            for (int i = 0; i < pending.ModelMaterialUpdates.Length; i++)
                            {
                                var (matId, newMat, fallback) = pending.ModelMaterialUpdates[i];
                                if (_materials.TryGetValue(matId, out var subMatSlot) &&
                                    pending.Sequence > subMatSlot.LastReloadSequence)
                                {
                                    subMatSlot.LastReloadSequence = pending.Sequence;
                                    subMatSlot.Asset = newMat;
                                    _materialFallbacks[matId] = fallback;
                                    uint matVer = ++subMatSlot.Version;
                                    RecordMaterialDependencies(matId, newMat);
                                    onChange?.Invoke(new AssetChange(AssetKind.Material, matId, matVer, subMatSlot.Uri));
                                }
                            }
                        }

                        modelSlot.Asset = pending.Model;
                        uint newModelVersion = ++modelSlot.Version;

                        RecordModelDependencies(pending.AssetId, pending.Model.Meshes, pending.Model.Materials, pending.ModelTextureIds ?? []);

                        committed++;
                        onChange?.Invoke(new AssetChange(AssetKind.Model, pending.AssetId, newModelVersion, pending.Uri));
                    }
                    break;
            }
        }

        if (committed > 0)
        {
            ownedReservation.CommitDelta(totalDelta);
        }

        return committed;
    }

    /// <summary>Registers mesh.</summary>
    public AssetHandle<AibouMesh> RegisterMesh(AibouMesh mesh)
    {
        lock (_residency.Gate)
        {
            ThrowIfDisposed();
            long bytes = mesh.EstimatedCpuBytes;
            using CacheReservation reservation = PrepareCacheAllocation(bytes);
            uint id = _assetStore.NextId();
            _meshes[id] = new AssetSlot<AibouMesh>(mesh) { Generated = true };
            _residency.Touch(id, _currentFrame);
            reservation.CommitAllocation(bytes);
            QueueUpload(new GpuUploadTicket(id, AssetKind.Mesh, 1u));
            return new AssetHandle<AibouMesh>(id);
        }
    }

    /// <summary>Indicates whether runtime mesh versions can change even without file hot reload.</summary>
    public bool HasGeneratedMeshUpdates { get; private set; }

    /// <summary>Replaces a standalone generated mesh between frames, reusing its upload slot.</summary>
    public void UpdateGeneratedMesh(AssetHandle<AibouMesh> handle, AibouMesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        lock (_residency.Gate)
        {
            ThrowIfDisposed();
            if (!_meshes.TryGetValue(handle.Id, out var slot) || handle.Generation != slot.Generation ||
                slot.Uri is not null || !slot.Generated)
            {
                throw new ArgumentException("Expected a live RegisterMesh handle.", nameof(handle));
            }
            long delta = mesh.EstimatedCpuBytes - slot.Asset.EstimatedCpuBytes;
            _residency.Retain(handle.Id);
            try
            {
                using CacheReservation reservation = PrepareCacheDelta(delta);
                slot.Asset = mesh;
                HasGeneratedMeshUpdates = true;
                _residency.Touch(handle.Id, _currentFrame);
                reservation.CommitDelta(delta);
                QueueUpload(new GpuUploadTicket(handle.Id, AssetKind.Mesh, ++slot.Version));
            }
            finally
            {
                _residency.Release(handle.Id);
            }
        }
    }

    /// <summary>Registers material.</summary>
    public AssetHandle<AibouMaterial> RegisterMaterial(AibouMaterial material)
    {
        lock (_residency.Gate)
        {
            ThrowIfDisposed();
            long bytes = ContentAssetEstimator.Estimate(material);
            using CacheReservation reservation = PrepareCacheAllocation(bytes);
            uint id = _assetStore.NextId();
            _materialFallbacks[id] = ComputeMaterialFallback(material);
            _materials[id] = new AssetSlot<AibouMaterial>(material);
            _residency.Touch(id, _currentFrame);
            reservation.CommitAllocation(bytes);
            RecordMaterialDependencies(id, material);
            return new AssetHandle<AibouMaterial>(id);
        }
    }

    /// <summary>Registers texture.</summary>
    public AssetHandle<AibouTexture> RegisterTexture(AibouTexture texture)
    {
        lock (_residency.Gate)
        {
            ThrowIfDisposed();
            ApplyRetroTexturePolicy(texture);
            long bytes = texture.EstimatedBytes;
            using CacheReservation reservation = PrepareCacheAllocation(bytes);
            uint id = _assetStore.NextId();
            _textures[id] = new AssetSlot<AibouTexture>(texture);
            _residency.Touch(id, _currentFrame);
            reservation.CommitAllocation(bytes);
            return new AssetHandle<AibouTexture>(id);
        }
    }

    /// <summary>Registers a runtime-generated skeleton for animation instances.</summary>
    /// <param name="skeleton">The skeleton to register.</param>
    /// <returns>The skeleton's content handle.</returns>
    public AssetHandle<AibouSkeleton> RegisterSkeleton(AibouSkeleton skeleton)
    {
        lock (_residency.Gate)
        {
            ThrowIfDisposed();
            ArgumentNullException.ThrowIfNull(skeleton);
            long bytes = ContentAssetEstimator.Estimate(skeleton);
            using CacheReservation reservation = PrepareCacheAllocation(bytes);
            uint id = _assetStore.NextId();
            _skeletons[id] = new AssetSlot<AibouSkeleton>(skeleton);
            _residency.Touch(id, _currentFrame);
            reservation.CommitAllocation(bytes);
            return new AssetHandle<AibouSkeleton>(id);
        }
    }

    /// <summary>Registers a runtime-generated animation clip.</summary>
    /// <param name="clip">The animation clip to register.</param>
    /// <returns>The clip's content handle.</returns>
    public AssetHandle<AibouAnimationClip> RegisterAnimationClip(AibouAnimationClip clip)
    {
        lock (_residency.Gate)
        {
            ThrowIfDisposed();
            ArgumentNullException.ThrowIfNull(clip);
            long bytes = ContentAssetEstimator.Estimate(clip);
            using CacheReservation reservation = PrepareCacheAllocation(bytes);
            uint id = _assetStore.NextId();
            _clips[id] = new AssetSlot<AibouAnimationClip>(clip);
            _residency.Touch(id, _currentFrame);
            reservation.CommitAllocation(bytes);
            return new AssetHandle<AibouAnimationClip>(id);
        }
    }

    /// <inheritdoc />
    public uint GetMeshVersion(AssetHandle<AibouMesh> handle)
    {
        lock (_residency.Gate)
        {
            return handle.IsValid && _meshes.TryGetValue(handle.Id, out var slot) && slot.Generation == handle.Generation ? slot.Version : 0u;
        }
    }

    /// <inheritdoc />
    public uint GetTextureVersion(AssetHandle<AibouTexture> handle)
    {
        lock (_residency.Gate)
        {
            return handle.IsValid && _textures.TryGetValue(handle.Id, out var slot) && slot.Generation == handle.Generation ? slot.Version : 0u;
        }
    }

    /// <inheritdoc />
    public uint GetMaterialVersion(AssetHandle<AibouMaterial> handle)
    {
        lock (_residency.Gate)
        {
            return handle.IsValid && _materials.TryGetValue(handle.Id, out var slot) && slot.Generation == handle.Generation ? slot.Version : 0u;
        }
    }

    /// <inheritdoc />
    public uint GetModelVersion(AssetHandle<AibouModel> handle)
    {
        lock (_residency.Gate)
        {
            return handle.IsValid && _models.TryGetValue(handle.Id, out var slot) && slot.Generation == handle.Generation ? slot.Version : 0u;
        }
    }

    /// <inheritdoc />
    public bool Retain<T>(AssetHandle<T> handle)
    {
        lock (_residency.Gate)
        {
            if (Volatile.Read(ref _disposed) != 0 || !IsCurrentHandle(handle))
            {
                return false;
            }

            _residency.Retain(handle.Id);
            _residency.Touch(handle.Id, _currentFrame);
            return true;
        }
    }

    /// <inheritdoc />
    public bool Release<T>(AssetHandle<T> handle)
    {
        lock (_residency.Gate)
        {
            if (Volatile.Read(ref _disposed) != 0 || !IsCurrentHandle(handle))
            {
                return false;
            }

            return _residency.Release(handle.Id);
        }
    }

    private bool IsCurrentHandle<T>(AssetHandle<T> handle)
    {
        if (!handle.IsValid)
        {
            return false;
        }

        if (typeof(T) == typeof(AibouModel))
        {
            return _models.TryGetValue(handle.Id, out var model) && model.Generation == handle.Generation;
        }

        if (typeof(T) == typeof(AibouMesh))
        {
            return _meshes.TryGetValue(handle.Id, out var mesh) && mesh.Generation == handle.Generation;
        }

        if (typeof(T) == typeof(AibouMaterial))
        {
            return _materials.TryGetValue(handle.Id, out var material) && material.Generation == handle.Generation;
        }

        if (typeof(T) == typeof(AibouTexture))
        {
            return _textures.TryGetValue(handle.Id, out var texture) && texture.Generation == handle.Generation;
        }

        if (typeof(T) == typeof(AibouSkeleton))
        {
            return _skeletons.TryGetValue(handle.Id, out var skeleton) && skeleton.Generation == handle.Generation;
        }

        if (typeof(T) == typeof(AibouAnimationClip))
        {
            return _clips.TryGetValue(handle.Id, out var clip) && clip.Generation == handle.Generation;
        }

        return false;
    }

    /// <summary>Attempts to get model.</summary>
    public bool TryGetModel(AssetHandle<AibouModel> handle, out AibouModel? model)
    {
        lock (_residency.Gate)
        {
            if (handle.IsValid && _models.TryGetValue(handle.Id, out var slot) && slot.Generation == handle.Generation)
            {
                _residency.Touch(handle.Id, _currentFrame);
                model = slot.Asset;
                return true;
            }
            model = null;
            return false;
        }
    }

    /// <summary>Attempts to get mesh.</summary>
    public bool TryGetMesh(AssetHandle<AibouMesh> handle, out AibouMesh? mesh)
    {
        lock (_residency.Gate)
        {
            if (handle.IsValid && _meshes.TryGetValue(handle.Id, out var slot) && slot.Generation == handle.Generation)
            {
                _residency.Touch(handle.Id, _currentFrame);
                mesh = slot.Asset;
                return true;
            }
            mesh = null;
            return false;
        }
    }

    /// <summary>Attempts to get material.</summary>
    public bool TryGetMaterial(AssetHandle<AibouMaterial> handle, out AibouMaterial? material)
    {
        lock (_residency.Gate)
        {
            if (handle.IsValid && _materials.TryGetValue(handle.Id, out var slot) && slot.Generation == handle.Generation)
            {
                _residency.Touch(handle.Id, _currentFrame);
                material = slot.Asset;
                return true;
            }
            material = null;
            return false;
        }
    }

    /// <inheritdoc />
    public bool TryGetMaterialFallback(AssetHandle<AibouMaterial> handle, out MaterialFallbackParameters parameters)
    {
        lock (_residency.Gate)
        {
            if (handle.IsValid &&
                _materials.TryGetValue(handle.Id, out var slot) &&
                slot.Generation == handle.Generation &&
                _materialFallbacks.TryGetValue(handle.Id, out parameters))
            {
                return true;
            }
            parameters = default;
            return false;
        }
    }

    /// <summary>Attempts to get texture.</summary>
    public bool TryGetTexture(AssetHandle<AibouTexture> handle, out AibouTexture? texture)
    {
        lock (_residency.Gate)
        {
            if (handle.IsValid && _textures.TryGetValue(handle.Id, out var slot) && slot.Generation == handle.Generation)
            {
                _residency.Touch(handle.Id, _currentFrame);
                texture = slot.Asset;
                return true;
            }
            texture = null;
            return false;
        }
    }

    /// <summary>Attempts to get skeleton.</summary>
    public bool TryGetSkeleton(AssetHandle<AibouSkeleton> handle, out AibouSkeleton? skeleton)
    {
        lock (_residency.Gate)
        {
            if (handle.IsValid && _skeletons.TryGetValue(handle.Id, out var slot) && slot.Generation == handle.Generation)
            {
                _residency.Touch(handle.Id, _currentFrame);
                skeleton = slot.Asset;
                return true;
            }
            skeleton = null;
            return false;
        }
    }

    /// <summary>Attempts to get animation clip.</summary>
    public bool TryGetAnimationClip(AssetHandle<AibouAnimationClip> handle, out AibouAnimationClip? clip)
    {
        lock (_residency.Gate)
        {
            if (handle.IsValid && _clips.TryGetValue(handle.Id, out var slot) && slot.Generation == handle.Generation)
            {
                _residency.Touch(handle.Id, _currentFrame);
                clip = slot.Asset;
                return true;
            }
            clip = null;
            return false;
        }
    }

    /// <summary>Attempts to dequeue upload.</summary>
    public bool TryDequeueUpload(out GpuUploadTicket ticket)
    {
        lock (_uploadGate)
        {
            while (true)
            {
                if (!_uploadQueue.TryDequeue(out ticket))
                {
                    PromoteOverflowUpload();
                    if (!_uploadQueue.TryDequeue(out ticket))
                    {
                        return false;
                    }
                }

                var key = (ticket.AssetId, ticket.Kind);
                if (!_latestUploads.TryGetValue(key, out var latest) || latest != ticket)
                {
                    PromoteOverflowUpload();
                    continue;
                }

                _latestUploads.Remove(key);
                long bytes = _uploadSizes.Remove(key, out long size) ? size : 0;
                _pendingUploadBytes -= bytes;
                ContentDiagnostics.UploadQueueDepth.Add(-1);
                ContentDiagnostics.UploadQueueBytes.Add(-bytes);
                PromoteOverflowUpload();
                return true;
            }
        }
    }

    /// <summary>Reports GPU residency after an upload or resource release at the renderer boundary.</summary>
    /// <param name="ticket">The versioned upload ticket reported by the GPU consumer.</param>
    /// <param name="byteCount">The resident GPU allocation size in bytes.</param>
    /// <param name="isResident">Whether this ticket now owns a GPU allocation.</param>
    /// <returns>Whether an allocation matched the current version or a matching allocation was released.</returns>
    public bool ReportGpuResidency(GpuUploadTicket ticket, long byteCount, bool isResident)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(byteCount);
        if (ticket.AssetId == 0 || ticket.Version == 0)
        {
            return false;
        }

        lock (_residency.Gate)
        {
            lock (_uploadGate)
            {
                if (Volatile.Read(ref _disposed) != 0)
                {
                    return false;
                }

                var key = (ticket.AssetId, ticket.Kind);
                long delta;
                if (isResident)
                {
                    uint currentVersion = ticket.Kind switch
                    {
                        AssetKind.Mesh => GetMeshVersion(new AssetHandle<AibouMesh>(ticket.AssetId)),
                        AssetKind.Texture => GetTextureVersion(new AssetHandle<AibouTexture>(ticket.AssetId)),
                        AssetKind.Material => GetMaterialVersion(new AssetHandle<AibouMaterial>(ticket.AssetId)),
                        AssetKind.Model => GetModelVersion(new AssetHandle<AibouModel>(ticket.AssetId)),
                        _ => 0
                    };
                    if (currentVersion != ticket.Version)
                    {
                        return false;
                    }

                    if (_gpuResidency.TryGetValue(key, out var existing) && existing.Version > ticket.Version)
                    {
                        return false;
                    }

                    long oldBytes = _gpuResidency.TryGetValue(key, out var current) ? current.Bytes : 0;
                    _gpuResidency[key] = (ticket.Version, byteCount);
                    delta = byteCount - oldBytes;
                }
                else
                {
                    if (!_gpuResidency.TryGetValue(key, out var existing) || existing.Version != ticket.Version)
                    {
                        return false;
                    }

                    _gpuResidency.Remove(key);
                    delta = -existing.Bytes;
                }

                Interlocked.Add(ref _gpuResidentBytes, delta);
                ContentDiagnostics.GpuResidentBytes.Add(delta);
                return true;
            }
        }
    }

    private void QueueUpload(in GpuUploadTicket ticket)
    {
        lock (_uploadGate)
        {
            var key = (ticket.AssetId, ticket.Kind);
            long bytes = ticket.Kind == AssetKind.Mesh &&
                _meshes.TryGetValue(ticket.AssetId, out var meshSlot)
                ? meshSlot.Asset.EstimatedCpuBytes
                : 0;
            using Activity? activity = ContentDiagnostics.ActivitySource.StartActivity("content.upload.enqueue");
            activity?.SetTag("asset.kind", ticket.Kind.ToString());
            activity?.SetTag("asset.id", ticket.AssetId);
            activity?.SetTag("asset.version", ticket.Version);
            activity?.SetTag("upload.bytes", bytes);
            ContentPipelineEventSource.Log.UploadQueued(ticket.AssetId, (int)ticket.Kind, ticket.Version, bytes);
            bool existed = _latestUploads.ContainsKey(key);
            long oldBytes = _uploadSizes.GetValueOrDefault(key);
            _latestUploads[key] = ticket;
            _uploadSizes[key] = bytes;
            _pendingUploadBytes += bytes - oldBytes;
            ContentDiagnostics.UploadQueueBytes.Add(bytes - oldBytes);
            if (!existed)
            {
                ContentDiagnostics.UploadQueueDepth.Add(1);
            }

            CompactUploadQueue();
            if (_overflowUploads.ContainsKey(key))
            {
                _overflowUploads[key] = ticket;
                return;
            }
            if (_uploadQueue.TryEnqueue(ticket))
            {
                return;
            }

            _overflowUploads[key] = ticket;
            Interlocked.Increment(ref _droppedUploads);
            ContentDiagnostics.UploadOverflow.Add(1);
        }
    }

    private void CompactUploadQueue()
    {
        if (_uploadQueue.Count == 0)
        {
            return;
        }

        var current = new List<GpuUploadTicket>(_uploadQueue.Count);
        while (_uploadQueue.TryDequeue(out var ticket))
        {
            var key = (ticket.AssetId, ticket.Kind);
            if (_latestUploads.TryGetValue(key, out var latest) && latest == ticket &&
                !_overflowUploads.ContainsKey(key))
            {
                current.Add(ticket);
            }
        }

        foreach (var ticket in current)
        {
            if (!_uploadQueue.TryEnqueue(ticket))
            {
                throw new InvalidOperationException("Compacted upload queue exceeded its configured capacity.");
            }
        }
    }

    private void PromoteOverflowUpload()
    {
        if (_overflowUploads.Count == 0 || _uploadQueue.Count >= _uploadQueue.Capacity)
        {
            return;
        }

        (uint Id, AssetKind Kind) selectedKey = default;
        GpuUploadTicket selectedTicket = default;
        bool found = false;
        foreach (var pair in _overflowUploads)
        {
            selectedKey = pair.Key;
            selectedTicket = pair.Value;
            found = true;
            break;
        }
        if (found)
        {
            _overflowUploads.Remove(selectedKey);
            if (_latestUploads.TryGetValue(selectedKey, out var latest) && latest == selectedTicket &&
                _uploadQueue.TryEnqueue(selectedTicket))
            {
                Interlocked.Increment(ref _recoveredUploads);
                ContentDiagnostics.UploadRecovered.Add(1);
            }
        }
    }

    /// <summary>Evicts cached assets that have no active references.</summary>
    public int EvictUnused(long targetBytesToFree)
    {
        lock (_residency.Gate)
        {
            return EvictUnusedLocked(targetBytesToFree);
        }
    }

    private int EvictUnusedLocked(long targetBytesToFree)
    {
        if (targetBytesToFree <= 0)
        {
            return 0;
        }

        long freed = 0;
        int evicted = 0;
        while (freed < targetBytesToFree)
        {
            int beforePass = evicted;
            foreach (var kv in _residency.GetLruCandidates())
            {
                if (freed >= targetBytesToFree)
                {
                    break;
                }

                if (_residency.IsPinned(kv.Key))
                {
                    continue;
                }

                if (_models.TryRemove(kv.Key, out var modelSlot))
                {
                    long freedBefore = freed;
                    long modelBytes = ContentAssetEstimator.Estimate(modelSlot.Asset);
                    freed += modelBytes;
                    _budgets.RecordRelease(MemoryDomain.AssetCache, modelBytes);
                    if (modelSlot.Uri is not null)
                    {
                        _uriCache.TryRemove(modelSlot.Uri, out _);
                    }

                    _residency.Remove(kv.Key);
                    var dependencies = _dependencies.RemoveModel(
                        kv.Key,
                        modelSlot.Asset.Meshes.Select(h => h.Id).ToArray(),
                        modelSlot.Asset.Materials.Select(h => h.Id).ToArray());
                    foreach (var mh in modelSlot.Asset.Meshes)
                    {
                        bool referenced = _dependencies.IsMeshReferenced(mh.Id);
                        if (!referenced && !_residency.IsPinned(mh.Id) && _meshes.TryRemove(mh.Id, out var meshSlot))
                        {
                            RemovePendingUpload(mh.Id, AssetKind.Mesh);
                            _residency.Remove(mh.Id);
                            freed += meshSlot.Asset.EstimatedCpuBytes;
                            _budgets.RecordRelease(MemoryDomain.AssetCache, meshSlot.Asset.EstimatedCpuBytes);
                            Interlocked.Increment(ref _evictedAssets);
                            evicted++;
                        }
                    }
                    foreach (var mat in modelSlot.Asset.Materials)
                    {
                        bool referenced = _dependencies.IsMaterialReferenced(mat.Id);
                        if (!referenced && !_residency.IsPinned(mat.Id) && _materials.TryRemove(mat.Id, out var materialSlot))
                        {
                            if (materialSlot.Uri is not null)
                            {
                                _materialUriCache.TryRemove(materialSlot.Uri, out _);
                            }

                            _materialFallbacks.TryRemove(mat.Id, out _);
                            _dependencies.ClearMaterial(mat.Id);
                            _residency.Remove(mat.Id);
                            long materialBytes = ContentAssetEstimator.Estimate(materialSlot.Asset);
                            freed += materialBytes;
                            _budgets.RecordRelease(MemoryDomain.AssetCache, materialBytes);
                            Interlocked.Increment(ref _evictedAssets);
                            evicted++;
                        }
                    }
                    foreach (var tex in dependencies.Textures)
                    {
                        bool referenced = _dependencies.IsTextureReferenced(tex);
                        if (!referenced && !_residency.IsPinned(tex) && _textures.TryRemove(tex, out var textureSlot))
                        {
                            if (textureSlot.Uri is not null)
                            {
                                _textureUriCache.TryRemove(textureSlot.Uri, out _);
                            }

                            _residency.Remove(tex);
                            freed += textureSlot.Asset.EstimatedBytes;
                            _budgets.RecordRelease(MemoryDomain.AssetCache, textureSlot.Asset.EstimatedBytes);
                            Interlocked.Increment(ref _evictedAssets);
                            evicted++;
                        }
                    }
                    if (modelSlot.Asset.Skeleton.IsValid && !_residency.IsPinned(modelSlot.Asset.Skeleton.Id) &&
                        !IsSkeletonReferenced(modelSlot.Asset.Skeleton.Id) && _skeletons.TryRemove(modelSlot.Asset.Skeleton.Id, out var skeletonSlot))
                    {
                        _residency.Remove(modelSlot.Asset.Skeleton.Id);
                        long skeletonBytes = ContentAssetEstimator.Estimate(skeletonSlot.Asset);
                        freed += skeletonBytes;
                        _budgets.RecordRelease(MemoryDomain.AssetCache, skeletonBytes);
                        Interlocked.Increment(ref _evictedAssets);
                        evicted++;
                    }
                    foreach (var animation in modelSlot.Asset.Animations)
                    {
                        if (!_residency.IsPinned(animation.Id) && !IsClipReferenced(animation.Id) && _clips.TryRemove(animation.Id, out var clipSlot))
                        {
                            _residency.Remove(animation.Id);
                            long clipBytes = ContentAssetEstimator.Estimate(clipSlot.Asset);
                            freed += clipBytes;
                            _budgets.RecordRelease(MemoryDomain.AssetCache, clipBytes);
                            Interlocked.Increment(ref _evictedAssets);
                            evicted++;
                        }
                    }

                    Interlocked.Increment(ref _evictedAssets);
                    Interlocked.Add(ref _evictedBytes, freed - freedBefore);
                    evicted++;
                }
                else if (TryEvictStandalone(kv.Key, out long assetBytes))
                {
                    freed += assetBytes;
                    Interlocked.Increment(ref _evictedAssets);
                    Interlocked.Add(ref _evictedBytes, assetBytes);
                    evicted++;
                }
            }
            if (evicted == beforePass)
            {
                break;
            }
        }
        return evicted;
    }

    private bool TryEvictStandalone(uint id, out long freedBytes)
    {
        freedBytes = 0;
        if (_meshes.TryGetValue(id, out var mesh) && !_dependencies.IsMeshReferenced(id) && _meshes.TryRemove(id, out _))
        {
            RemovePendingUpload(id, AssetKind.Mesh);
            freedBytes = mesh.Asset.EstimatedCpuBytes;
            _budgets.RecordRelease(MemoryDomain.AssetCache, freedBytes);
        }
        else if (_materials.TryGetValue(id, out var material) && !_dependencies.IsMaterialReferenced(id) && _materials.TryRemove(id, out _))
        {
            if (material.Uri is not null)
            {
                _materialUriCache.TryRemove(material.Uri, out _);
            }

            _materialFallbacks.TryRemove(id, out _);
            _dependencies.ClearMaterial(id);
            freedBytes = ContentAssetEstimator.Estimate(material.Asset);
            _budgets.RecordRelease(MemoryDomain.AssetCache, freedBytes);
        }
        else if (_textures.TryGetValue(id, out var texture) && !_dependencies.IsTextureReferenced(id) && _textures.TryRemove(id, out _))
        {
            if (texture.Uri is not null)
            {
                _textureUriCache.TryRemove(texture.Uri, out _);
            }

            freedBytes = texture.Asset.EstimatedBytes;
            _budgets.RecordRelease(MemoryDomain.AssetCache, freedBytes);
        }
        else if (_skeletons.TryGetValue(id, out var skeleton) && !IsSkeletonReferenced(id) && _skeletons.TryRemove(id, out _))
        {
            freedBytes = ContentAssetEstimator.Estimate(skeleton.Asset);
            _budgets.RecordRelease(MemoryDomain.AssetCache, freedBytes);
        }
        else if (_clips.TryGetValue(id, out var clip) && !IsClipReferenced(id) && _clips.TryRemove(id, out _))
        {
            freedBytes = ContentAssetEstimator.Estimate(clip.Asset);
            _budgets.RecordRelease(MemoryDomain.AssetCache, freedBytes);
        }
        else
        {
            return false;
        }

        _residency.Remove(id);
        return true;
    }

    private void RemovePendingUpload(uint id, AssetKind kind)
    {
        lock (_uploadGate)
        {
            var key = (id, kind);
            _overflowUploads.Remove(key);
            if (_latestUploads.Remove(key))
            {
                long bytes = _uploadSizes.Remove(key, out long size) ? size : 0;
                _pendingUploadBytes -= bytes;
                ContentDiagnostics.UploadQueueDepth.Add(-1);
                ContentDiagnostics.UploadQueueBytes.Add(-bytes);
            }
            CompactUploadQueue();
            PromoteOverflowUpload();
        }
    }

    private bool IsSkeletonReferenced(uint id) =>
        _models.Values.Any(slot => slot.Asset.Skeleton.IsValid && slot.Asset.Skeleton.Id == id);

    private bool IsClipReferenced(uint id) =>
        _models.Values.Any(slot => slot.Asset.Animations.Any(handle => handle.Id == id));

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _shutdown.Cancel();
        _loadScheduler.Dispose();
        _shutdown.Dispose();
        lock (_residency.Gate)
        {
            long residentBytes = _models.Values.Sum(slot => ContentAssetEstimator.Estimate(slot.Asset)) +
                _meshes.Values.Sum(slot => slot.Asset.EstimatedCpuBytes) +
                _materials.Values.Sum(slot => ContentAssetEstimator.Estimate(slot.Asset)) +
                _textures.Values.Sum(slot => slot.Asset.EstimatedBytes) +
                _skeletons.Values.Sum(slot => ContentAssetEstimator.Estimate(slot.Asset)) +
                _clips.Values.Sum(slot => ContentAssetEstimator.Estimate(slot.Asset));
            _budgets.RecordRelease(MemoryDomain.AssetCache, residentBytes);
            _models.Clear();
            _meshes.Clear();
            _materials.Clear();
            _materialFallbacks.Clear();
            _textures.Clear();
            _skeletons.Clear();
            _clips.Clear();
            lock (_uploadGate)
            {
                _uploadQueue.Clear();
                if (_latestUploads.Count > 0)
                {
                    ContentDiagnostics.UploadQueueDepth.Add(-_latestUploads.Count);
                }

                if (_pendingUploadBytes > 0)
                {
                    ContentDiagnostics.UploadQueueBytes.Add(-_pendingUploadBytes);
                }

                _overflowUploads.Clear();
                _latestUploads.Clear();
                _uploadSizes.Clear();
                _pendingUploadBytes = 0;
                if (_gpuResidentBytes != 0)
                {
                    ContentDiagnostics.GpuResidentBytes.Add(-_gpuResidentBytes);
                    Interlocked.Exchange(ref _gpuResidentBytes, 0);
                }
                _gpuResidency.Clear();
            }
            _modelFlights.Clear();
            _materialFlights.Clear();
            _textureFlights.Clear();
            while (_pendingReloads.TryDequeue(out _))
            { }
            _dependencies.Clear();
            _residency.Clear();
        }
    }

    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

    private void ApplyRetroTexturePolicy(AibouTexture texture)
    {
        if (RetroTexturePolicy != RetroTexturePolicy.None)
        {
            RetroTextureQuantizer.QuantizeRgb555(texture,
                RetroTexturePolicy == RetroTexturePolicy.Rgb555Dithered,
                RetroTexturePolicy is RetroTexturePolicy.Rgb555Stp1BitAlpha or RetroTexturePolicy.Rgb555Stp1BitAlphaNoMips);
        }

        if (RetroTexturePolicy is RetroTexturePolicy.Rgb555NoMips or RetroTexturePolicy.Rgb555Stp1BitAlphaNoMips)
        {
            texture.GenerateMips = false;
        }
    }

    private static MaterialFallbackParameters ComputeMaterialFallback(AibouMaterial material) => new()
    {
        BaseColor = material.GetVector(MaterialParameterNames.BaseColor, Vector4.One),
        ShadeColor = material.GetVector(MaterialParameterNames.ShadeColor, new Vector4(0.65f, 0.58f, 0.72f, 1f)),
        RimColor = material.GetVector(MaterialParameterNames.RimColor, new Vector4(0.9f, 0.95f, 1f, 0f)),
        MaterialParams = new Vector4(
            material.ShadingModel == MaterialShadingModel.MToon ? 1f : 0f,
            material.GetScalar(MaterialParameterNames.Metallic),
            material.GetScalar(MaterialParameterNames.Roughness, 0.8f),
            material.GetScalar(MaterialParameterNames.ShadeShift, -0.1f)),
        MToonParams = new Vector2(material.GetScalar(MaterialParameterNames.Toony, 0.85f),
            material.GetScalar(MaterialParameterNames.RimPower, 3f)),
        AlphaCutoff = material.AlphaCutoff
    };

    private void RecordMaterialDependencies(uint materialId, AibouMaterial material)
    {
        _dependencies.RecordMaterial(materialId, material);
    }

    private void RecordModelDependencies(
        uint modelId,
        AssetHandle<AibouMesh>[] meshHandles,
        AssetHandle<AibouMaterial>[] matHandles,
        AssetHandle<AibouTexture>[] texHandles)
    {
        var texIds = new uint[texHandles.Length];
        for (int i = 0; i < texHandles.Length; i++)
        {
            texIds[i] = texHandles[i].Id;
        }

        RecordModelDependencies(modelId, meshHandles, matHandles, texIds);
    }

    private void RecordModelDependencies(
        uint modelId,
        AssetHandle<AibouMesh>[] meshHandles,
        AssetHandle<AibouMaterial>[] matHandles,
        uint[] texIds)
    {
        _dependencies.RecordModel(modelId, meshHandles, matHandles, texIds);
    }

}
