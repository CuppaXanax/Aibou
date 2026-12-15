using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Content.Materials;
using Aibou.Core.Hosting;
using Aibou.Core.Memory;
using Aibou.Core.Reload;
using StbImageSharp;

namespace Aibou.Content;

/// <summary>Represents content manager.</summary>
public sealed class ContentManager : IContentManager, IEngineSubsystem
{
    private sealed class AssetSlot<T>
    {
        public T Asset;
        public readonly uint Generation;
        public uint Version;
        public long LastReloadSequence;
        public string? Uri;

        public AssetSlot(T asset, uint generation = 1, uint version = 1, string? uri = null)
        {
            Asset = asset;
            Generation = generation;
            Version = version;
            Uri = uri;
        }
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
        public (uint MeshId, AibouMesh Mesh)[]? ModelMeshUpdates { get; init; }
        public (uint MaterialId, AibouMaterial Material, MaterialFallbackParameters Fallback)[]? ModelMaterialUpdates { get; init; }
        public uint[]? ModelTextureIds { get; init; }
    }

    private readonly ContentSystemOptions _options;
    private readonly MemoryBudgetTracker _budgets;
    private readonly List<IContentProvider> _providers = [];
    private readonly List<IAssetImporter> _importers = [];
    private readonly HashSet<string> _customMaterialTemplates = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<uint, AssetSlot<AibouModel>> _models = new();
    private readonly ConcurrentDictionary<uint, AssetSlot<AibouMesh>> _meshes = new();
    private readonly ConcurrentDictionary<uint, AssetSlot<AibouMaterial>> _materials = new();
    private readonly ConcurrentDictionary<uint, MaterialFallbackParameters> _materialFallbacks = new();
    private readonly ConcurrentDictionary<uint, AssetSlot<AibouTexture>> _textures = new();
    private readonly ConcurrentDictionary<uint, AssetSlot<AibouSkeleton>> _skeletons = new();
    private readonly ConcurrentDictionary<uint, AssetSlot<AibouAnimationClip>> _clips = new();
    private readonly ConcurrentDictionary<string, AssetHandle<AibouModel>> _uriCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, AssetHandle<AibouMaterial>> _materialUriCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, AssetHandle<AibouTexture>> _textureUriCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<uint, long> _lastUsedFrame = new();

    private readonly object _dependencyLock = new();
    private readonly Dictionary<uint, HashSet<uint>> _textureToMaterials = new();
    private readonly Dictionary<uint, HashSet<uint>> _materialToTextures = new();
    private readonly Dictionary<uint, HashSet<uint>> _materialToModels = new();
    private readonly Dictionary<uint, HashSet<uint>> _meshToModels = new();
    private readonly Dictionary<uint, HashSet<uint>> _textureToModels = new();
    private readonly Dictionary<uint, (uint[] Meshes, uint[] Materials, uint[] Textures)> _modelDependencies = new();

    private readonly ConcurrentQueue<PendingReload> _pendingReloads = new();
    private readonly FixedRingQueue<GpuUploadTicket> _uploadQueue = new(1024);
    private uint _nextId;
    private long _reloadSequence;
    private ulong _currentFrame;

    /// <summary>Gets the name.</summary>
    public string Name => "Aibou.Content";
    /// <summary>Gets the execution order.</summary>
    public int ExecutionOrder => -50;
    /// <summary>Gets the loaded model count.</summary>
    public int LoadedModelCount => _models.Count;
    /// <summary>Color quantization applied when textures are registered.</summary>
    public RetroTexturePolicy RetroTexturePolicy
    {
        get => _options.RetroTexturePolicy;
        set => _options.RetroTexturePolicy = value;
    }

    /// <summary>Initializes a new instance of <see cref="ContentManager"/>.</summary>
    public ContentManager(ContentSystemOptions options, MemoryBudgetTracker budgets)
    {
        _options = options;
        _budgets = budgets;
        _budgets.SetBudget(MemoryDomain.AssetCache, options.CacheBudgetBytes);
        _providers.Add(new FileSystemContentProvider(options.ContentRoot));
        _importers.Add(new GltfAssetImporter());
        _importers.Add(new VrmAssetImporter());
        _importers.Add(new PmxAssetImporter());
    }

    /// <summary>Registers provider.</summary>
    public void RegisterProvider(IContentProvider provider) => _providers.Insert(0, provider);
    /// <summary>Registers importer.</summary>
    public void RegisterImporter(IAssetImporter importer) => _importers.Insert(0, importer);

    /// <summary>
    /// Registers a custom shader template name so <see cref="LoadMaterialAsync"/> accepts it during validation.
    /// </summary>
    /// <param name="templateName">The shader template identifier.</param>
    public void RegisterMaterialTemplateName(string templateName)
    {
        if (!string.IsNullOrWhiteSpace(templateName))
        {
            _customMaterialTemplates.Add(templateName);
        }
    }

    /// <summary>Performs the load material async operation.</summary>
    public async Task<AssetHandle<AibouMaterial>> LoadMaterialAsync(string uri, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        string normalizedUri = NormalizeUri(uri);

        if (_materialUriCache.TryGetValue(normalizedUri, out var existing) && _materials.ContainsKey(existing.Id))
        {
            return existing;
        }

        IContentProvider provider = _providers.FirstOrDefault(p => p.CanHandle(uri))
            ?? throw new InvalidOperationException($"No IContentProvider registered for URI '{uri}'.");

        MaterialAssetDto? dto;
        await using (Stream stream = await provider.OpenReadAsync(uri, cancellationToken).ConfigureAwait(false))
        {
            dto = await JsonSerializer.DeserializeAsync(stream, MaterialJsonContext.Default.MaterialAssetDto, cancellationToken).ConfigureAwait(false);
        }

        if (dto is null)
            throw new InvalidDataException($"Material file '{uri}' deserialized to null.");

        MaterialAssetValidator.Validate(dto, _customMaterialTemplates);
        AibouMaterial material = MaterialAssetValidator.ToMaterial(dto, Path.GetFileNameWithoutExtension(normalizedUri));

        if (dto.Textures is not null)
        {
            foreach (var (name, textureUri) in dto.Textures)
                if (!string.IsNullOrWhiteSpace(textureUri))
                    material.SetTexture(name, await LoadTextureRelativeAsync(normalizedUri, textureUri, cancellationToken).ConfigureAwait(false));
        }

        var handle = RegisterMaterial(material);
        if (_materials.TryGetValue(handle.Id, out var slot))
            slot.Uri = normalizedUri;
        _materialUriCache[normalizedUri] = handle;
        return handle;
    }

    /// <summary>
    /// Loads and decodes a 2D texture image (PNG/JPEG/BMP/TGA) from the registered <see cref="IContentProvider"/> chain into an RGBA8 <see cref="AibouTexture"/>.
    /// </summary>
    public async Task<AssetHandle<AibouTexture>> LoadTextureAsync(string uri, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        string normalizedUri = NormalizeUri(uri);

        if (_textureUriCache.TryGetValue(normalizedUri, out var existing) && _textures.ContainsKey(existing.Id))
        {
            return existing;
        }

        IContentProvider provider = _providers.FirstOrDefault(p => p.CanHandle(uri))
            ?? throw new InvalidOperationException($"No IContentProvider registered for texture URI '{uri}'.");

        await using Stream stream = await provider.OpenReadAsync(uri, cancellationToken).ConfigureAwait(false);
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
        ms.Position = 0;

        ImageResult image = ImageResult.FromStream(ms, ColorComponents.RedGreenBlueAlpha);
        var tex = new AibouTexture
        {
            Name = Path.GetFileName(normalizedUri),
            Width = (uint)image.Width,
            Height = (uint)image.Height,
            RgbaPixels = image.Data
        };
        var handle = RegisterTexture(tex);
        if (_textures.TryGetValue(handle.Id, out var slot))
            slot.Uri = normalizedUri;
        _textureUriCache[normalizedUri] = handle;
        return handle;
    }

    private Task<AssetHandle<AibouTexture>> LoadTextureRelativeAsync(
        string baseUri,
        string textureUri,
        CancellationToken cancellationToken)
    {
        string resolvedUri = ResolveRelativeUri(baseUri, textureUri);
        return LoadTextureAsync(resolvedUri, cancellationToken);
    }

    private static string NormalizeUri(string uri) => uri.Replace('\\', '/');

    private static string ResolveRelativeUri(string baseUri, string relativeUri)
    {
        if (relativeUri.Contains("://", StringComparison.Ordinal) || Path.IsPathRooted(relativeUri))
            return NormalizeUri(relativeUri);

        string normalizedBase = NormalizeUri(baseUri);
        int lastSlash = normalizedBase.LastIndexOf('/', StringComparison.Ordinal);
        if (lastSlash < 0)
            return NormalizeUri(relativeUri);

        string dir = normalizedBase[..(lastSlash + 1)];
        string combined = dir + NormalizeUri(relativeUri);

        // Preserve any URI scheme prefix (e.g. "mem://" or "pak://") while normalizing dot segments
        int schemeIdx = combined.IndexOf("://", StringComparison.Ordinal);
        string prefix = schemeIdx >= 0 ? combined[..(schemeIdx + 3)] : string.Empty;
        string pathPart = schemeIdx >= 0 ? combined[(schemeIdx + 3)..] : combined;

        var segments = new List<string>();
        foreach (string seg in pathPart.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (seg == ".") continue;
            if (seg == ".." && segments.Count > 0)
            {
                segments.RemoveAt(segments.Count - 1);
            }
            else
            {
                segments.Add(seg);
            }
        }
        return prefix + string.Join('/', segments);
    }

    /// <summary>Performs the initialize operation.</summary>
    public void Initialize(IAibouServiceProvider services)
    {
        foreach (var p in services.GetServices<IContentProvider>()) RegisterProvider(p);
        foreach (var imp in services.GetServices<IAssetImporter>()) RegisterImporter(imp);
    }

    /// <summary>Performs the tick operation.</summary>
    public void Tick(FrameContext context)
    {
        _currentFrame = context.FrameIndex;
        if (HotReloadFeature.IsSupported)
        {
            CommitReloads();
        }
    }

    /// <summary>Performs the shutdown operation.</summary>
    public void Shutdown() { }

    /// <summary>Performs the load model async operation.</summary>
    public async Task<AssetHandle<AibouModel>> LoadModelAsync(string uri, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        string normalizedUri = NormalizeUri(uri);

        if (_uriCache.TryGetValue(normalizedUri, out var existing) && _models.ContainsKey(existing.Id))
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
            if (i < pkg.MaterialTextureIndices.Count)
            {
                foreach (var (name, index) in pkg.MaterialTextureIndices[i])
                    if ((uint)index < (uint)texHandles.Length)
                        pkg.Materials[i].SetTexture(name, texHandles[index]);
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
            _skeletons[sid] = new AssetSlot<AibouSkeleton>(pkg.Skeleton);
            skelHandle = new AssetHandle<AibouSkeleton>(sid);
        }

        var animHandles = new AssetHandle<AibouAnimationClip>[pkg.Animations.Count];
        for (int i = 0; i < pkg.Animations.Count; i++)
        {
            uint aid = Interlocked.Increment(ref _nextId);
            _clips[aid] = new AssetSlot<AibouAnimationClip>(pkg.Animations[i]);
            animHandles[i] = new AssetHandle<AibouAnimationClip>(aid);
        }

        uint modelId = Interlocked.Increment(ref _nextId);
        var model = new AibouModel
        {
            Name = pkg.Name,
            SourceUri = normalizedUri,
            Meshes = meshHandles,
            Materials = matHandles,
            Primitives = primitives,
            Bounds = combinedBounds,
            Skeleton = skelHandle,
            Animations = animHandles,
            ExpressionMorphMap = new Dictionary<string, int>(pkg.ExpressionMorphMap, StringComparer.OrdinalIgnoreCase)
        };

        _models[modelId] = new AssetSlot<AibouModel>(model, uri: normalizedUri);
        _lastUsedFrame[modelId] = (long)_currentFrame;
        var handle = new AssetHandle<AibouModel>(modelId);
        _uriCache[normalizedUri] = handle;

        if (HotReloadFeature.IsSupported)
        {
            RecordModelDependencies(modelId, meshHandles, matHandles, texHandles);
        }

        return handle;
    }

    /// <inheritdoc />
    public async Task<bool> ReloadAsync(string uri, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        if (!HotReloadFeature.IsSupported)
            return false;

        string normalizedUri = NormalizeUri(uri);
        if (!_textureUriCache.ContainsKey(normalizedUri) &&
            !_materialUriCache.ContainsKey(normalizedUri) &&
            !_uriCache.ContainsKey(normalizedUri))
        {
            return false;
        }

        IContentProvider? provider = _providers.FirstOrDefault(p => p.CanHandle(uri));
        if (provider is null)
            return false;

        await using Stream stream = await provider.OpenReadAsync(uri, cancellationToken).ConfigureAwait(false);
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
        return await ReloadFromBytesAsync(uri, ms.GetBuffer().AsMemory(0, (int)ms.Length), cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> ReloadFromBytesAsync(string uri, ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        if (!HotReloadFeature.IsSupported)
            return false;

        cancellationToken.ThrowIfCancellationRequested();
        string normalizedUri = NormalizeUri(uri);
        long sequence = Interlocked.Increment(ref _reloadSequence);

        if (_textureUriCache.TryGetValue(normalizedUri, out var texHandle) && _textures.ContainsKey(texHandle.Id))
        {
            ImageResult image = DecodeImageFromBytes(data);
            var tex = new AibouTexture
            {
                Name = Path.GetFileName(normalizedUri),
                Width = (uint)image.Width,
                Height = (uint)image.Height,
                RgbaPixels = image.Data
            };
            ApplyRetroTexturePolicy(tex);
            _pendingReloads.Enqueue(new PendingReload
            {
                Kind = AssetKind.Texture,
                AssetId = texHandle.Id,
                Sequence = sequence,
                Uri = normalizedUri,
                Texture = tex
            });
            return true;
        }

        if (_materialUriCache.TryGetValue(normalizedUri, out var matHandle) && _materials.ContainsKey(matHandle.Id))
        {
            MaterialAssetDto? dto = JsonSerializer.Deserialize(data.Span, MaterialJsonContext.Default.MaterialAssetDto);
            if (dto is null)
                throw new InvalidDataException($"Material file '{uri}' deserialized to null.");

            MaterialAssetValidator.Validate(dto, _customMaterialTemplates);
            AibouMaterial material = MaterialAssetValidator.ToMaterial(dto, Path.GetFileNameWithoutExtension(normalizedUri));

            if (dto.Textures is not null)
            {
                foreach (var (name, textureUri) in dto.Textures)
                    if (!string.IsNullOrWhiteSpace(textureUri))
                        material.SetTexture(name, await LoadTextureRelativeAsync(normalizedUri, textureUri, cancellationToken).ConfigureAwait(false));
            }

            _pendingReloads.Enqueue(new PendingReload
            {
                Kind = AssetKind.Material,
                AssetId = matHandle.Id,
                Sequence = sequence,
                Uri = normalizedUri,
                Material = material,
                MaterialFallback = ComputeMaterialFallback(material)
            });
            return true;
        }

        if (_uriCache.TryGetValue(normalizedUri, out var modelHandle) &&
            _models.TryGetValue(modelHandle.Id, out var existingModelSlot))
        {
            IAssetImporter? importer = _importers.FirstOrDefault(i => i.CanImport(normalizedUri));
            if (importer is null)
                return false;

            using MemoryStream ms = CreateReadOnlyMemoryStream(data);
            AibouModelPackage pkg = await importer.ImportModelAsync(normalizedUri, ms, cancellationToken).ConfigureAwait(false);
            AibouModel existingModel = existingModelSlot.Asset;

            var texHandles = new AssetHandle<AibouTexture>[pkg.Textures.Count];
            var texIds = new uint[pkg.Textures.Count];
            for (int i = 0; i < pkg.Textures.Count; i++)
            {
                texHandles[i] = RegisterTexture(pkg.Textures[i]);
                texIds[i] = texHandles[i].Id;
            }

            var matHandles = new AssetHandle<AibouMaterial>[pkg.Materials.Count];
            var matUpdates = new List<(uint MaterialId, AibouMaterial Material, MaterialFallbackParameters Fallback)>();
            for (int i = 0; i < pkg.Materials.Count; i++)
            {
                if (i < pkg.MaterialTextureIndices.Count)
                {
                    foreach (var (name, index) in pkg.MaterialTextureIndices[i])
                        if ((uint)index < (uint)texHandles.Length)
                            pkg.Materials[i].SetTexture(name, texHandles[index]);
                }

                if (i < existingModel.Materials.Length && _materials.ContainsKey(existingModel.Materials[i].Id))
                {
                    matHandles[i] = existingModel.Materials[i];
                    matUpdates.Add((matHandles[i].Id, pkg.Materials[i], ComputeMaterialFallback(pkg.Materials[i])));
                }
                else
                {
                    matHandles[i] = RegisterMaterial(pkg.Materials[i]);
                }
            }

            var meshHandles = new AssetHandle<AibouMesh>[pkg.Meshes.Count];
            var meshUpdates = new List<(uint MeshId, AibouMesh Mesh)>();
            var primitives = new ModelPrimitiveBinding[pkg.Meshes.Count];
            var combinedBounds = Core.Math.BoundingBox.Empty;
            for (int i = 0; i < pkg.Meshes.Count; i++)
            {
                if (i < existingModel.Meshes.Length && _meshes.ContainsKey(existingModel.Meshes[i].Id))
                {
                    meshHandles[i] = existingModel.Meshes[i];
                    meshUpdates.Add((meshHandles[i].Id, pkg.Meshes[i]));
                }
                else
                {
                    meshHandles[i] = RegisterMesh(pkg.Meshes[i]);
                }

                combinedBounds.Encapsulate(pkg.Meshes[i].Bounds.Min);
                combinedBounds.Encapsulate(pkg.Meshes[i].Bounds.Max);

                int matIdx = i < pkg.MeshMaterialIndices.Count ? pkg.MeshMaterialIndices[i] : 0;
                if (matIdx < 0 || matIdx >= matHandles.Length) matIdx = 0;
                primitives[i] = new ModelPrimitiveBinding(meshHandles[i], matHandles[matIdx]);
            }

            var newModel = new AibouModel
            {
                Name = pkg.Name,
                SourceUri = normalizedUri,
                Meshes = meshHandles,
                Materials = matHandles,
                Primitives = primitives,
                Bounds = combinedBounds,
                Skeleton = existingModel.Skeleton,
                Animations = existingModel.Animations,
                ExpressionMorphMap = new Dictionary<string, int>(pkg.ExpressionMorphMap, StringComparer.OrdinalIgnoreCase)
            };

            _pendingReloads.Enqueue(new PendingReload
            {
                Kind = AssetKind.Model,
                AssetId = modelHandle.Id,
                Sequence = sequence,
                Uri = normalizedUri,
                Model = newModel,
                ModelMeshUpdates = meshUpdates.Count > 0 ? meshUpdates.ToArray() : null,
                ModelMaterialUpdates = matUpdates.Count > 0 ? matUpdates.ToArray() : null,
                ModelTextureIds = texIds
            });
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public int CommitReloads(Action<AssetChange>? onChange = null)
    {
        if (_pendingReloads.IsEmpty)
            return 0;

        int committed = 0;
        HashSet<uint>? notifiedMaterials = null;
        HashSet<uint>? notifiedModels = null;

        while (_pendingReloads.TryDequeue(out var pending))
        {
            switch (pending.Kind)
            {
                case AssetKind.Texture:
                    if (pending.Texture is not null && _textures.TryGetValue(pending.AssetId, out var texSlot))
                    {
                        if (pending.Sequence <= texSlot.LastReloadSequence)
                            continue;

                        AibouTexture oldTex = texSlot.Asset;
                        texSlot.LastReloadSequence = pending.Sequence;
                        texSlot.Asset = pending.Texture;
                        uint newVersion = ++texSlot.Version;

                        _budgets.RecordRelease(MemoryDomain.AssetCache, oldTex.EstimatedBytes);
                        _budgets.RecordAllocation(MemoryDomain.AssetCache, pending.Texture.EstimatedBytes);
                        committed++;

                        if (onChange is not null)
                        {
                            onChange(new AssetChange(AssetKind.Texture, pending.AssetId, newVersion, pending.Uri));
                            CascadeTextureDependents(pending.AssetId, onChange, ref notifiedMaterials, ref notifiedModels);
                        }
                    }
                    break;

                case AssetKind.Material:
                    if (pending.Material is not null && _materials.TryGetValue(pending.AssetId, out var matSlot))
                    {
                        if (pending.Sequence <= matSlot.LastReloadSequence)
                            continue;

                        matSlot.LastReloadSequence = pending.Sequence;
                        matSlot.Asset = pending.Material;
                        _materialFallbacks[pending.AssetId] = pending.MaterialFallback;
                        uint newVersion = ++matSlot.Version;

                        if (HotReloadFeature.IsSupported)
                        {
                            RecordMaterialDependencies(pending.AssetId, pending.Material);
                        }

                        committed++;

                        if (onChange is not null)
                        {
                            onChange(new AssetChange(AssetKind.Material, pending.AssetId, newVersion, pending.Uri));
                            CascadeMaterialDependents(pending.AssetId, onChange, ref notifiedModels);
                        }
                    }
                    break;

                case AssetKind.Mesh:
                    if (pending.Mesh is not null && _meshes.TryGetValue(pending.AssetId, out var meshSlot))
                    {
                        if (pending.Sequence <= meshSlot.LastReloadSequence)
                            continue;

                        AibouMesh oldMesh = meshSlot.Asset;
                        meshSlot.LastReloadSequence = pending.Sequence;
                        meshSlot.Asset = pending.Mesh;
                        uint newVersion = ++meshSlot.Version;

                        _budgets.RecordRelease(MemoryDomain.AssetCache, oldMesh.EstimatedCpuBytes);
                        _budgets.RecordAllocation(MemoryDomain.AssetCache, pending.Mesh.EstimatedCpuBytes);
                        _uploadQueue.TryEnqueue(new GpuUploadTicket(pending.AssetId, AssetKind.Mesh, newVersion));
                        committed++;

                        if (onChange is not null)
                        {
                            onChange(new AssetChange(AssetKind.Mesh, pending.AssetId, newVersion, pending.Uri));
                            CascadeMeshDependents(pending.AssetId, onChange, ref notifiedModels);
                        }
                    }
                    break;

                case AssetKind.Model:
                    if (pending.Model is not null && _models.TryGetValue(pending.AssetId, out var modelSlot))
                    {
                        if (pending.Sequence <= modelSlot.LastReloadSequence)
                            continue;

                        modelSlot.LastReloadSequence = pending.Sequence;

                        if (pending.ModelMeshUpdates is not null)
                        {
                            for (int i = 0; i < pending.ModelMeshUpdates.Length; i++)
                            {
                                var (meshId, newMesh) = pending.ModelMeshUpdates[i];
                                if (_meshes.TryGetValue(meshId, out var subMeshSlot))
                                {
                                    AibouMesh oldSubMesh = subMeshSlot.Asset;
                                    subMeshSlot.Asset = newMesh;
                                    uint meshVer = ++subMeshSlot.Version;
                                    _budgets.RecordRelease(MemoryDomain.AssetCache, oldSubMesh.EstimatedCpuBytes);
                                    _budgets.RecordAllocation(MemoryDomain.AssetCache, newMesh.EstimatedCpuBytes);
                                    _uploadQueue.TryEnqueue(new GpuUploadTicket(meshId, AssetKind.Mesh, meshVer));
                                    onChange?.Invoke(new AssetChange(AssetKind.Mesh, meshId, meshVer, subMeshSlot.Uri));
                                }
                            }
                        }

                        if (pending.ModelMaterialUpdates is not null)
                        {
                            for (int i = 0; i < pending.ModelMaterialUpdates.Length; i++)
                            {
                                var (matId, newMat, fallback) = pending.ModelMaterialUpdates[i];
                                if (_materials.TryGetValue(matId, out var subMatSlot))
                                {
                                    subMatSlot.Asset = newMat;
                                    _materialFallbacks[matId] = fallback;
                                    uint matVer = ++subMatSlot.Version;
                                    if (HotReloadFeature.IsSupported)
                                        RecordMaterialDependencies(matId, newMat);
                                    onChange?.Invoke(new AssetChange(AssetKind.Material, matId, matVer, subMatSlot.Uri));
                                }
                            }
                        }

                        modelSlot.Asset = pending.Model;
                        uint newModelVersion = ++modelSlot.Version;

                        if (HotReloadFeature.IsSupported)
                        {
                            RecordModelDependencies(pending.AssetId, pending.Model.Meshes, pending.Model.Materials, pending.ModelTextureIds ?? []);
                        }

                        committed++;
                        onChange?.Invoke(new AssetChange(AssetKind.Model, pending.AssetId, newModelVersion, pending.Uri));
                    }
                    break;
            }
        }

        return committed;
    }

    /// <summary>Registers mesh.</summary>
    public AssetHandle<AibouMesh> RegisterMesh(AibouMesh mesh)
    {
        uint id = Interlocked.Increment(ref _nextId);
        _meshes[id] = new AssetSlot<AibouMesh>(mesh);
        _budgets.RecordAllocation(MemoryDomain.AssetCache, mesh.EstimatedCpuBytes);
        _uploadQueue.TryEnqueue(new GpuUploadTicket(id, AssetKind.Mesh, 1u));
        return new AssetHandle<AibouMesh>(id);
    }

    /// <summary>Registers material.</summary>
    public AssetHandle<AibouMaterial> RegisterMaterial(AibouMaterial material)
    {
        uint id = Interlocked.Increment(ref _nextId);
        _materialFallbacks[id] = ComputeMaterialFallback(material);
        _materials[id] = new AssetSlot<AibouMaterial>(material);
        if (HotReloadFeature.IsSupported)
        {
            RecordMaterialDependencies(id, material);
        }
        return new AssetHandle<AibouMaterial>(id);
    }

    /// <summary>Registers texture.</summary>
    public AssetHandle<AibouTexture> RegisterTexture(AibouTexture texture)
    {
        ApplyRetroTexturePolicy(texture);
        uint id = Interlocked.Increment(ref _nextId);
        _textures[id] = new AssetSlot<AibouTexture>(texture);
        _budgets.RecordAllocation(MemoryDomain.AssetCache, texture.EstimatedBytes);
        return new AssetHandle<AibouTexture>(id);
    }

    /// <summary>Registers a runtime-generated skeleton for animation instances.</summary>
    /// <param name="skeleton">The skeleton to register.</param>
    /// <returns>The skeleton's content handle.</returns>
    public AssetHandle<AibouSkeleton> RegisterSkeleton(AibouSkeleton skeleton)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        uint id = Interlocked.Increment(ref _nextId);
        _skeletons[id] = new AssetSlot<AibouSkeleton>(skeleton);
        return new AssetHandle<AibouSkeleton>(id);
    }

    /// <summary>Registers a runtime-generated animation clip.</summary>
    /// <param name="clip">The animation clip to register.</param>
    /// <returns>The clip's content handle.</returns>
    public AssetHandle<AibouAnimationClip> RegisterAnimationClip(AibouAnimationClip clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        uint id = Interlocked.Increment(ref _nextId);
        _clips[id] = new AssetSlot<AibouAnimationClip>(clip);
        return new AssetHandle<AibouAnimationClip>(id);
    }

    /// <inheritdoc />
    public uint GetMeshVersion(AssetHandle<AibouMesh> handle) =>
        handle.IsValid && _meshes.TryGetValue(handle.Id, out var slot) && slot.Generation == handle.Generation ? slot.Version : 0u;

    /// <inheritdoc />
    public uint GetTextureVersion(AssetHandle<AibouTexture> handle) =>
        handle.IsValid && _textures.TryGetValue(handle.Id, out var slot) && slot.Generation == handle.Generation ? slot.Version : 0u;

    /// <inheritdoc />
    public uint GetMaterialVersion(AssetHandle<AibouMaterial> handle) =>
        handle.IsValid && _materials.TryGetValue(handle.Id, out var slot) && slot.Generation == handle.Generation ? slot.Version : 0u;

    /// <inheritdoc />
    public uint GetModelVersion(AssetHandle<AibouModel> handle) =>
        handle.IsValid && _models.TryGetValue(handle.Id, out var slot) && slot.Generation == handle.Generation ? slot.Version : 0u;

    /// <summary>Attempts to get model.</summary>
    public bool TryGetModel(AssetHandle<AibouModel> handle, out AibouModel? model)
    {
        if (handle.IsValid && _models.TryGetValue(handle.Id, out var slot) && slot.Generation == handle.Generation)
        {
            _lastUsedFrame[handle.Id] = (long)_currentFrame;
            model = slot.Asset;
            return true;
        }
        model = null;
        return false;
    }

    /// <summary>Attempts to get mesh.</summary>
    public bool TryGetMesh(AssetHandle<AibouMesh> handle, out AibouMesh? mesh)
    {
        if (handle.IsValid && _meshes.TryGetValue(handle.Id, out var slot) && slot.Generation == handle.Generation)
        {
            mesh = slot.Asset;
            return true;
        }
        mesh = null;
        return false;
    }

    /// <summary>Attempts to get material.</summary>
    public bool TryGetMaterial(AssetHandle<AibouMaterial> handle, out AibouMaterial? material)
    {
        if (handle.IsValid && _materials.TryGetValue(handle.Id, out var slot) && slot.Generation == handle.Generation)
        {
            material = slot.Asset;
            return true;
        }
        material = null;
        return false;
    }

    /// <inheritdoc />
    public bool TryGetMaterialFallback(AssetHandle<AibouMaterial> handle, out MaterialFallbackParameters parameters)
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

    /// <summary>Attempts to get texture.</summary>
    public bool TryGetTexture(AssetHandle<AibouTexture> handle, out AibouTexture? texture)
    {
        if (handle.IsValid && _textures.TryGetValue(handle.Id, out var slot) && slot.Generation == handle.Generation)
        {
            texture = slot.Asset;
            return true;
        }
        texture = null;
        return false;
    }

    /// <summary>Attempts to get skeleton.</summary>
    public bool TryGetSkeleton(AssetHandle<AibouSkeleton> handle, out AibouSkeleton? skeleton)
    {
        if (handle.IsValid && _skeletons.TryGetValue(handle.Id, out var slot) && slot.Generation == handle.Generation)
        {
            skeleton = slot.Asset;
            return true;
        }
        skeleton = null;
        return false;
    }

    /// <summary>Attempts to get animation clip.</summary>
    public bool TryGetAnimationClip(AssetHandle<AibouAnimationClip> handle, out AibouAnimationClip? clip)
    {
        if (handle.IsValid && _clips.TryGetValue(handle.Id, out var slot) && slot.Generation == handle.Generation)
        {
            clip = slot.Asset;
            return true;
        }
        clip = null;
        return false;
    }

    /// <summary>Attempts to dequeue upload.</summary>
    public bool TryDequeueUpload(out GpuUploadTicket ticket) => _uploadQueue.TryDequeue(out ticket);

    /// <summary>Performs the evict unused operation.</summary>
    public int EvictUnused(long targetBytesToFree)
    {
        long freed = 0;
        int evicted = 0;
        foreach (var kv in _lastUsedFrame.OrderBy(k => k.Value))
        {
            if (freed >= targetBytesToFree) break;
            if (_models.TryRemove(kv.Key, out var modelSlot))
            {
                foreach (var mh in modelSlot.Asset.Meshes)
                {
                    if (_meshes.TryRemove(mh.Id, out var meshSlot))
                    {
                        freed += meshSlot.Asset.EstimatedCpuBytes;
                        _budgets.RecordRelease(MemoryDomain.AssetCache, meshSlot.Asset.EstimatedCpuBytes);
                    }
                }
                evicted++;
            }
        }
        return evicted;
    }

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose()
    {
        _models.Clear();
        _meshes.Clear();
        _materials.Clear();
        _materialFallbacks.Clear();
        _textures.Clear();
        _skeletons.Clear();
        _clips.Clear();
        _uploadQueue.Clear();
        while (_pendingReloads.TryDequeue(out _)) { }
        lock (_dependencyLock)
        {
            _textureToMaterials.Clear();
            _materialToTextures.Clear();
            _materialToModels.Clear();
            _meshToModels.Clear();
            _textureToModels.Clear();
            _modelDependencies.Clear();
        }
    }

    private void ApplyRetroTexturePolicy(AibouTexture texture)
    {
        if (RetroTexturePolicy != RetroTexturePolicy.None)
            RetroTextureQuantizer.QuantizeRgb555(texture,
                RetroTexturePolicy == RetroTexturePolicy.Rgb555Dithered,
                RetroTexturePolicy is RetroTexturePolicy.Rgb555Stp1BitAlpha or RetroTexturePolicy.Rgb555Stp1BitAlphaNoMips);
        if (RetroTexturePolicy is RetroTexturePolicy.Rgb555NoMips or RetroTexturePolicy.Rgb555Stp1BitAlphaNoMips)
            texture.GenerateMips = false;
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

    private static ImageResult DecodeImageFromBytes(ReadOnlyMemory<byte> data)
    {
        using MemoryStream ms = CreateReadOnlyMemoryStream(data);
        return ImageResult.FromStream(ms, ColorComponents.RedGreenBlueAlpha);
    }

    private static MemoryStream CreateReadOnlyMemoryStream(ReadOnlyMemory<byte> data)
    {
        if (MemoryMarshal.TryGetArray(data, out ArraySegment<byte> segment) && segment.Array is not null)
        {
            return new MemoryStream(segment.Array, segment.Offset, segment.Count, writable: false);
        }
        return new MemoryStream(data.ToArray(), writable: false);
    }

    private void RecordMaterialDependencies(uint materialId, AibouMaterial material)
    {
        lock (_dependencyLock)
        {
            if (_materialToTextures.TryGetValue(materialId, out var oldTextures))
            {
                foreach (uint oldTexId in oldTextures)
                {
                    if (_textureToMaterials.TryGetValue(oldTexId, out var mats))
                        mats.Remove(materialId);
                }
                oldTextures.Clear();
            }

            foreach (var (_, texHandle) in material.Textures)
            {
                if (!texHandle.IsValid) continue;
                if (!_textureToMaterials.TryGetValue(texHandle.Id, out var mats))
                {
                    mats = [];
                    _textureToMaterials[texHandle.Id] = mats;
                }
                mats.Add(materialId);

                if (oldTextures is null)
                {
                    oldTextures = [];
                    _materialToTextures[materialId] = oldTextures;
                }
                oldTextures.Add(texHandle.Id);
            }
        }
    }

    private void RecordModelDependencies(
        uint modelId,
        AssetHandle<AibouMesh>[] meshHandles,
        AssetHandle<AibouMaterial>[] matHandles,
        AssetHandle<AibouTexture>[] texHandles)
    {
        var texIds = new uint[texHandles.Length];
        for (int i = 0; i < texHandles.Length; i++) texIds[i] = texHandles[i].Id;
        RecordModelDependencies(modelId, meshHandles, matHandles, texIds);
    }

    private void RecordModelDependencies(
        uint modelId,
        AssetHandle<AibouMesh>[] meshHandles,
        AssetHandle<AibouMaterial>[] matHandles,
        uint[] texIds)
    {
        lock (_dependencyLock)
        {
            if (_modelDependencies.TryGetValue(modelId, out var prev))
            {
                foreach (uint id in prev.Meshes)
                    if (_meshToModels.TryGetValue(id, out var set)) set.Remove(modelId);
                foreach (uint id in prev.Materials)
                    if (_materialToModels.TryGetValue(id, out var set)) set.Remove(modelId);
                foreach (uint id in prev.Textures)
                    if (_textureToModels.TryGetValue(id, out var set)) set.Remove(modelId);
            }

            var meshIds = new uint[meshHandles.Length];
            for (int i = 0; i < meshHandles.Length; i++)
            {
                uint id = meshHandles[i].Id;
                meshIds[i] = id;
                if (id == 0) continue;
                if (!_meshToModels.TryGetValue(id, out var set)) _meshToModels[id] = set = [];
                set.Add(modelId);
            }

            var matIds = new uint[matHandles.Length];
            for (int i = 0; i < matHandles.Length; i++)
            {
                uint id = matHandles[i].Id;
                matIds[i] = id;
                if (id == 0) continue;
                if (!_materialToModels.TryGetValue(id, out var set)) _materialToModels[id] = set = [];
                set.Add(modelId);
            }

            for (int i = 0; i < texIds.Length; i++)
            {
                uint id = texIds[i];
                if (id == 0) continue;
                if (!_textureToModels.TryGetValue(id, out var set)) _textureToModels[id] = set = [];
                set.Add(modelId);
            }

            _modelDependencies[modelId] = (meshIds, matIds, texIds);
        }
    }

    private void CascadeTextureDependents(
        uint textureId,
        Action<AssetChange> onChange,
        ref HashSet<uint>? notifiedMaterials,
        ref HashSet<uint>? notifiedModels)
    {
        uint[]? dependentMaterials = null;
        uint[]? dependentModels = null;
        lock (_dependencyLock)
        {
            if (_textureToMaterials.TryGetValue(textureId, out var matSet) && matSet.Count > 0)
            {
                dependentMaterials = [.. matSet];
            }
            if (_textureToModels.TryGetValue(textureId, out var modelSet) && modelSet.Count > 0)
            {
                dependentModels = [.. modelSet];
            }
        }

        if (dependentMaterials is not null)
        {
            notifiedMaterials ??= [];
            for (int i = 0; i < dependentMaterials.Length; i++)
            {
                uint matId = dependentMaterials[i];
                if (notifiedMaterials.Add(matId) && _materials.TryGetValue(matId, out var matSlot))
                {
                    onChange(new AssetChange(AssetKind.Material, matId, matSlot.Version, matSlot.Uri));
                    CascadeMaterialDependents(matId, onChange, ref notifiedModels);
                }
            }
        }

        if (dependentModels is not null)
        {
            notifiedModels ??= [];
            for (int i = 0; i < dependentModels.Length; i++)
            {
                uint modelId = dependentModels[i];
                if (notifiedModels.Add(modelId) && _models.TryGetValue(modelId, out var modelSlot))
                {
                    onChange(new AssetChange(AssetKind.Model, modelId, modelSlot.Version, modelSlot.Uri));
                }
            }
        }
    }

    private void CascadeMaterialDependents(uint materialId, Action<AssetChange> onChange, ref HashSet<uint>? notifiedModels)
    {
        uint[]? dependentModels = null;
        lock (_dependencyLock)
        {
            if (_materialToModels.TryGetValue(materialId, out var modelSet) && modelSet.Count > 0)
            {
                dependentModels = [.. modelSet];
            }
        }

        if (dependentModels is not null)
        {
            notifiedModels ??= [];
            for (int i = 0; i < dependentModels.Length; i++)
            {
                uint modelId = dependentModels[i];
                if (notifiedModels.Add(modelId) && _models.TryGetValue(modelId, out var modelSlot))
                {
                    onChange(new AssetChange(AssetKind.Model, modelId, modelSlot.Version, modelSlot.Uri));
                }
            }
        }
    }

    private void CascadeMeshDependents(uint meshId, Action<AssetChange> onChange, ref HashSet<uint>? notifiedModels)
    {
        uint[]? dependentModels = null;
        lock (_dependencyLock)
        {
            if (_meshToModels.TryGetValue(meshId, out var modelSet) && modelSet.Count > 0)
            {
                dependentModels = [.. modelSet];
            }
        }

        if (dependentModels is not null)
        {
            notifiedModels ??= [];
            for (int i = 0; i < dependentModels.Length; i++)
            {
                uint modelId = dependentModels[i];
                if (notifiedModels.Add(modelId) && _models.TryGetValue(modelId, out var modelSlot))
                {
                    onChange(new AssetChange(AssetKind.Model, modelId, modelSlot.Version, modelSlot.Uri));
                }
            }
        }
    }
}
