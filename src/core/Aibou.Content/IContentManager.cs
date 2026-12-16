using Aibou.Content.Assets;
using Aibou.Core.Reload;

namespace Aibou.Content;

/// <summary>Loads assets and exposes their versioned handles.</summary>
/// <remarks>Concurrent loads of the same kind and normalized URI share work. Cancellation stops an
/// individual wait, not the shared decode. A cache hit can complete synchronously.</remarks>
public interface IContentManager
{
    /// <summary>Imports a model and registers its component assets before returning its handle.</summary>
    Task<AssetHandle<AibouModel>> LoadModelAsync(string uri, CancellationToken cancellationToken = default);
    /// <summary>Imports a model with the selected scheduling priority.</summary>
    Task<AssetHandle<AibouModel>> LoadModelAsync(string uri, ContentLoadPriority priority, CancellationToken cancellationToken = default);
    /// <summary>Validates a material and resolves its texture references relative to the material URI.</summary>
    Task<AssetHandle<AibouMaterial>> LoadMaterialAsync(string uri, CancellationToken cancellationToken = default);
    /// <summary>Loads a material with the selected scheduling priority.</summary>
    Task<AssetHandle<AibouMaterial>> LoadMaterialAsync(string uri, ContentLoadPriority priority, CancellationToken cancellationToken = default);
    /// <summary>Decodes a texture to RGBA pixels. GPU residency is separate from CPU loading.</summary>
    Task<AssetHandle<AibouTexture>> LoadTextureAsync(string uri, CancellationToken cancellationToken = default);
    /// <summary>Loads a texture with the selected scheduling priority.</summary>
    Task<AssetHandle<AibouTexture>> LoadTextureAsync(string uri, ContentLoadPriority priority, CancellationToken cancellationToken = default);
    /// <summary>Attempts to get model.</summary>
    bool TryGetModel(AssetHandle<AibouModel> handle, out AibouModel? model);
    /// <summary>Attempts to get mesh.</summary>
    bool TryGetMesh(AssetHandle<AibouMesh> handle, out AibouMesh? mesh);
    /// <summary>Attempts to get material.</summary>
    bool TryGetMaterial(AssetHandle<AibouMaterial> handle, out AibouMaterial? material);
    /// <summary>
    /// Gets the fallback root-constant parameters precomputed when a material was registered.
    /// </summary>
    /// <param name="handle">The material handle.</param>
    /// <param name="parameters">Receives the packed parameters.</param>
    /// <returns>Whether the material was found.</returns>
    bool TryGetMaterialFallback(AssetHandle<AibouMaterial> handle, out MaterialFallbackParameters parameters);
    /// <summary>Attempts to get texture.</summary>
    bool TryGetTexture(AssetHandle<AibouTexture> handle, out AibouTexture? texture);
    /// <summary>Attempts to get skeleton.</summary>
    bool TryGetSkeleton(AssetHandle<AibouSkeleton> handle, out AibouSkeleton? skeleton);
    /// <summary>Attempts to get animation clip.</summary>
    bool TryGetAnimationClip(AssetHandle<AibouAnimationClip> handle, out AibouAnimationClip? clip);
    /// <summary>Gets the current content version of the specified mesh handle, or zero when invalid or evicted.</summary>
    /// <param name="handle">The mesh asset handle.</param>
    /// <returns>The monotonically increasing slot version, or <c>0</c> if the handle is invalid.</returns>
    uint GetMeshVersion(AssetHandle<AibouMesh> handle);
    /// <summary>Gets the current content version of the specified texture handle, or zero when invalid or evicted.</summary>
    /// <param name="handle">The texture asset handle.</param>
    /// <returns>The monotonically increasing slot version, or <c>0</c> if the handle is invalid.</returns>
    uint GetTextureVersion(AssetHandle<AibouTexture> handle);
    /// <summary>Gets the current content version of the specified material handle, or zero when invalid or evicted.</summary>
    /// <param name="handle">The material asset handle.</param>
    /// <returns>The monotonically increasing slot version, or <c>0</c> if the handle is invalid.</returns>
    uint GetMaterialVersion(AssetHandle<AibouMaterial> handle);
    /// <summary>Gets the current content version of the specified model handle, or zero when invalid or evicted.</summary>
    /// <param name="handle">The model asset handle.</param>
    /// <returns>The monotonically increasing slot version, or <c>0</c> if the handle is invalid.</returns>
    uint GetModelVersion(AssetHandle<AibouModel> handle);
    /// <summary>Retains an asset so budget eviction cannot reclaim it until a matching release.</summary>
    bool Retain<T>(AssetHandle<T> handle);
    /// <summary>Releases one explicit asset reference previously acquired with <see cref="Retain{T}"/>.</summary>
    bool Release<T>(AssetHandle<T> handle);
    /// <summary>
    /// Asynchronously re-reads an already loaded asset from the registered <see cref="IContentProvider"/> chain
    /// and queues an in-place swap to be applied by <see cref="CommitReloads"/>.
    /// </summary>
    /// <param name="uri">The logical URI of the previously loaded asset.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if a reload was decoded and queued; otherwise <see langword="false"/>.</returns>
    Task<bool> ReloadAsync(string uri, CancellationToken cancellationToken = default);
    /// <summary>
    /// Asynchronously decodes raw asset bytes pushed from a local or remote source for an already loaded asset
    /// and queues an in-place swap to be applied by <see cref="CommitReloads"/>.
    /// </summary>
    /// <param name="uri">The logical URI of the previously loaded asset.</param>
    /// <param name="data">The raw encoded asset bytes.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if a reload was decoded and queued; otherwise <see langword="false"/>.</returns>
    Task<bool> ReloadFromBytesAsync(string uri, ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default);
    /// <summary>
    /// Commits all pending decoded reloads at a safe frame boundary, updating asset slots in place,
    /// incrementing versions, adjusting memory budgets, and notifying dependents.
    /// </summary>
    /// <param name="onChange">Optional callback invoked for each committed asset change and cascaded dependent.</param>
    /// <returns>The number of asset slots committed.</returns>
    int CommitReloads(Action<AssetChange>? onChange = null);
    /// <summary>Registers mesh.</summary>
    AssetHandle<AibouMesh> RegisterMesh(AibouMesh mesh);
    /// <summary>Registers material.</summary>
    AssetHandle<AibouMaterial> RegisterMaterial(AibouMaterial material);
    /// <summary>Registers texture.</summary>
    AssetHandle<AibouTexture> RegisterTexture(AibouTexture texture);
    /// <summary>Attempts to dequeue upload.</summary>
    bool TryDequeueUpload(out GpuUploadTicket ticket);
    /// <summary>Reports GPU allocation changes from the upload consumer without transferring resource ownership. Allocations must match the current version; releases must match the reported resident version.</summary>
    bool ReportGpuResidency(GpuUploadTicket ticket, long byteCount, bool isResident);
    /// <summary>Gets the number of pending GPU upload tickets.</summary>
    int PendingUploadCount { get; }
    /// <summary>Gets GPU bytes currently reported as resident by the upload consumer.</summary>
    long GpuResidentBytes { get; }
    /// <summary>Gets the CPU byte size represented by pending GPU upload tickets.</summary>
    long PendingUploadBytes { get; }
    /// <summary>Gets the number of distinct load operations waiting for a decode slot.</summary>
    int LoadQueueDepth { get; }
    /// <summary>Gets cumulative time that load operations have waited for a decode slot.</summary>
    TimeSpan TotalLoadQueueWait { get; }
    /// <summary>Gets the number of load operations that completed or cancelled a queue wait.</summary>
    long LoadQueueWaitCount { get; }
    /// <summary>Gets the number of distinct loads rejected because the queue was saturated.</summary>
    long LoadQueueSaturationCount { get; }
    /// <summary>Gets the tracked CPU asset-cache residency in bytes.</summary>
    long CpuResidentBytes { get; }
    /// <summary>Gets the number of upload tickets discarded after queue overflow.</summary>
    long DroppedUploadCount { get; }
    /// <summary>Gets the number of overflow upload tickets recovered for later draining.</summary>
    long RecoveredUploadCount { get; }
    /// <summary>Gets the number of load requests.</summary>
    long LoadRequestCount { get; }
    /// <summary>Gets the number of requests served from the in-memory cache.</summary>
    long CacheHitCount { get; }
    /// <summary>Gets the number of requests joined to an existing load.</summary>
    long SharedLoadCount { get; }
    /// <summary>Gets the number of cancelled waiters.</summary>
    long CancelledLoadWaiterCount { get; }
    /// <summary>Gets the number of failed loads.</summary>
    long FailedLoadCount { get; }
    /// <summary>Gets the number of evicted assets.</summary>
    long EvictedAssetCount { get; }
    /// <summary>Gets the number of bytes reclaimed through eviction.</summary>
    long EvictedBytes { get; }
    /// <summary>Gets the number of cache budget warning events.</summary>
    long CacheBudgetWarningCount { get; }
    /// <summary>Gets the number of insertions rejected by the configured cache budget policy.</summary>
    long CacheBudgetRejectionCount { get; }
    /// <summary>Gets the loaded model count.</summary>
    int LoadedModelCount { get; }
    /// <summary>Evicts cached assets that have no active references.</summary>
    int EvictUnused(long targetBytesToFree);
}
