using System.Collections.Concurrent;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Hosting;
using Aibou.Core.Memory;

namespace Aibou.Content;

public sealed class ContentManager : IContentManager, IEngineSubsystem
{
    private readonly ContentSystemOptions _options;
    private readonly MemoryBudgetTracker _budgets;
    private readonly List<IContentProvider> _providers = [];
    private readonly List<IAssetImporter> _importers = [];

    private readonly ConcurrentDictionary<uint, AibouModel> _models = new();
    private readonly ConcurrentDictionary<uint, AibouMesh> _meshes = new();
    private readonly ConcurrentDictionary<uint, AibouMaterial> _materials = new();
    private readonly ConcurrentDictionary<uint, AibouTexture> _textures = new();
    private readonly ConcurrentDictionary<uint, AibouSkeleton> _skeletons = new();
    private readonly ConcurrentDictionary<uint, AibouAnimationClip> _clips = new();
    private readonly ConcurrentDictionary<string, AssetHandle<AibouModel>> _uriCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<uint, long> _lastUsedFrame = new();

    private readonly FixedRingQueue<GpuUploadTicket> _uploadQueue = new(1024);
    private uint _nextId;
    private ulong _currentFrame;

    public string Name => "Aibou.Content";
    public int ExecutionOrder => -50;
    public int LoadedModelCount => _models.Count;

    public ContentManager(ContentSystemOptions options, MemoryBudgetTracker budgets)
    {
        _options = options;
        _budgets = budgets;
        _budgets.SetBudget(MemoryDomain.AssetCache, options.CacheBudgetBytes);
        _providers.Add(new FileSystemContentProvider(options.ContentRoot));
        _importers.Add(new GltfVrmAssetImporter());
    }

    public void RegisterProvider(IContentProvider provider) => _providers.Insert(0, provider);
    public void RegisterImporter(IAssetImporter importer) => _importers.Insert(0, importer);

    public void Initialize(IAibouServiceProvider services)
    {
        foreach (var p in services.GetServices<IContentProvider>()) RegisterProvider(p);
        foreach (var imp in services.GetServices<IAssetImporter>()) RegisterImporter(imp);
    }

    public void Tick(FrameContext context)
    {
        _currentFrame = context.FrameIndex;
    }

    public void Shutdown() { }

    public async Task<AssetHandle<AibouModel>> LoadModelAsync(string uri, CancellationToken cancellationToken = default)
    {
        if (_uriCache.TryGetValue(uri, out var existing) && _models.ContainsKey(existing.Id))
        {
            _lastUsedFrame[existing.Id] = (long)_currentFrame;
            return existing;
        }

        IContentProvider provider = _providers.FirstOrDefault(p => p.CanHandle(uri))
            ?? throw new InvalidOperationException($"No IContentProvider registered for URI '{uri}'.");
        IAssetImporter importer = _importers.FirstOrDefault(i => i.CanImport(uri))
            ?? throw new InvalidOperationException($"No IAssetImporter registered for URI '{uri}'.");

        await using Stream stream = await provider.OpenReadAsync(uri, cancellationToken).ConfigureAwait(false);
        AibouModelPackage pkg = await importer.ImportModelAsync(uri, stream, cancellationToken).ConfigureAwait(false);

        var texHandles = new AssetHandle<AibouTexture>[pkg.Textures.Count];
        for (int i = 0; i < pkg.Textures.Count; i++)
            texHandles[i] = RegisterTexture(pkg.Textures[i]);

        var matHandles = new AssetHandle<AibouMaterial>[pkg.Materials.Count];
        for (int i = 0; i < pkg.Materials.Count; i++)
        {
            if (i < pkg.MaterialBaseTextureIndices.Count &&
                pkg.MaterialBaseTextureIndices[i] >= 0 &&
                pkg.MaterialBaseTextureIndices[i] < texHandles.Length)
            {
                pkg.Materials[i].BaseColorTexture = texHandles[pkg.MaterialBaseTextureIndices[i]];
            }
            matHandles[i] = RegisterMaterial(pkg.Materials[i]);
        }

        var meshHandles = new AssetHandle<AibouMesh>[pkg.Meshes.Count];
        var primitives = new ModelPrimitiveBinding[pkg.Meshes.Count];
        var combinedBounds = Core.Math.BoundingBox.Empty;
        for (int i = 0; i < pkg.Meshes.Count; i++)
        {
            meshHandles[i] = RegisterMesh(pkg.Meshes[i]);
            combinedBounds.Encapsulate(pkg.Meshes[i].Bounds.Min);
            combinedBounds.Encapsulate(pkg.Meshes[i].Bounds.Max);

            int matIdx = i < pkg.MeshMaterialIndices.Count ? pkg.MeshMaterialIndices[i] : 0;
            if (matIdx < 0 || matIdx >= matHandles.Length) matIdx = 0;
            primitives[i] = new ModelPrimitiveBinding(meshHandles[i], matHandles[matIdx]);
        }

        AssetHandle<AibouSkeleton> skelHandle = AssetHandle<AibouSkeleton>.Invalid;
        if (pkg.Skeleton is not null)
        {
            uint sid = Interlocked.Increment(ref _nextId);
            _skeletons[sid] = pkg.Skeleton;
            skelHandle = new AssetHandle<AibouSkeleton>(sid);
        }

        var animHandles = new AssetHandle<AibouAnimationClip>[pkg.Animations.Count];
        for (int i = 0; i < pkg.Animations.Count; i++)
        {
            uint aid = Interlocked.Increment(ref _nextId);
            _clips[aid] = pkg.Animations[i];
            animHandles[i] = new AssetHandle<AibouAnimationClip>(aid);
        }

        uint modelId = Interlocked.Increment(ref _nextId);
        var model = new AibouModel
        {
            Name = pkg.Name,
            SourceUri = uri,
            Meshes = meshHandles,
            Materials = matHandles,
            Primitives = primitives,
            Bounds = combinedBounds,
            Skeleton = skelHandle,
            Animations = animHandles,
            ExpressionMorphMap = new Dictionary<string, int>(pkg.ExpressionMorphMap, StringComparer.OrdinalIgnoreCase)
        };

        _models[modelId] = model;
        _lastUsedFrame[modelId] = (long)_currentFrame;
        var handle = new AssetHandle<AibouModel>(modelId);
        _uriCache[uri] = handle;
        return handle;
    }

    public AssetHandle<AibouMesh> RegisterMesh(AibouMesh mesh)
    {
        uint id = Interlocked.Increment(ref _nextId);
        _meshes[id] = mesh;
        _budgets.RecordAllocation(MemoryDomain.AssetCache, mesh.EstimatedCpuBytes);
        _uploadQueue.TryEnqueue(new GpuUploadTicket(id, "Mesh"));
        return new AssetHandle<AibouMesh>(id);
    }

    public AssetHandle<AibouMaterial> RegisterMaterial(AibouMaterial material)
    {
        uint id = Interlocked.Increment(ref _nextId);
        _materials[id] = material;
        return new AssetHandle<AibouMaterial>(id);
    }

    public AssetHandle<AibouTexture> RegisterTexture(AibouTexture texture)
    {
        uint id = Interlocked.Increment(ref _nextId);
        _textures[id] = texture;
        _budgets.RecordAllocation(MemoryDomain.AssetCache, texture.EstimatedBytes);
        return new AssetHandle<AibouTexture>(id);
    }

    public bool TryGetModel(AssetHandle<AibouModel> handle, out AibouModel? model)
    {
        if (_models.TryGetValue(handle.Id, out model))
        {
            _lastUsedFrame[handle.Id] = (long)_currentFrame;
            return true;
        }
        return false;
    }

    public bool TryGetMesh(AssetHandle<AibouMesh> handle, out AibouMesh? mesh) => _meshes.TryGetValue(handle.Id, out mesh);
    public bool TryGetMaterial(AssetHandle<AibouMaterial> handle, out AibouMaterial? material) => _materials.TryGetValue(handle.Id, out material);
    public bool TryGetTexture(AssetHandle<AibouTexture> handle, out AibouTexture? texture) => _textures.TryGetValue(handle.Id, out texture);
    public bool TryGetSkeleton(AssetHandle<AibouSkeleton> handle, out AibouSkeleton? skeleton) => _skeletons.TryGetValue(handle.Id, out skeleton);
    public bool TryGetAnimationClip(AssetHandle<AibouAnimationClip> handle, out AibouAnimationClip? clip) => _clips.TryGetValue(handle.Id, out clip);
    public bool TryDequeueUpload(out GpuUploadTicket ticket) => _uploadQueue.TryDequeue(out ticket);

    public int EvictUnused(long targetBytesToFree)
    {
        long freed = 0;
        int evicted = 0;
        foreach (var kv in _lastUsedFrame.OrderBy(k => k.Value))
        {
            if (freed >= targetBytesToFree) break;
            if (_models.TryRemove(kv.Key, out var model))
            {
                foreach (var mh in model.Meshes)
                {
                    if (_meshes.TryRemove(mh.Id, out var mesh))
                    {
                        freed += mesh.EstimatedCpuBytes;
                        _budgets.RecordRelease(MemoryDomain.AssetCache, mesh.EstimatedCpuBytes);
                    }
                }
                evicted++;
            }
        }
        return evicted;
    }

    public void Dispose()
    {
        _models.Clear();
        _meshes.Clear();
        _materials.Clear();
        _skeletons.Clear();
        _clips.Clear();
        _uploadQueue.Clear();
    }
}
