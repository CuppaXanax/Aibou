using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Content.Assets;
using Aibou.RHI;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Caches compiled GPU pipeline state objects keyed by <see cref="PipelineVariantKey"/> with zero-allocation steady-state lookups and transactional shader hot reload.
/// </summary>
public sealed class PipelineVariantCache
{
    /// <summary>
    /// Render target layout ID for the 4-MRT forward opaque/cutout pass.
    /// </summary>
    public const byte TargetLayoutForwardMain = 0;

    /// <summary>
    /// Render target layout ID for the single-HDR-target transparent forward pass.
    /// </summary>
    public const byte TargetLayoutTransparent = 1;

    /// <summary>
    /// Render target layout ID for the depth-only shadow caster pass.
    /// </summary>
    public const byte TargetLayoutShadowCaster = 2;

    /// <summary>
    /// Render target layout ID for the 3-MRT reflective shadow map pass.
    /// </summary>
    public const byte TargetLayoutRsmCaster = 3;

    /// <summary>
    /// Four scene MRTs with depth for opaque inverted hull outlines.
    /// </summary>
    public const byte TargetLayoutOutline = 4;

    /// <summary>Single-channel linear depth and camera depth-stencil.</summary>
    public const byte TargetLayoutDepthPrePass = 5;
    /// <summary>Four scene targets plus three compact material G-buffer targets and depth.</summary>
    internal const byte TargetLayoutGBuffer = 6;

    private static readonly RHIVertexElement[] StandardVertexLayout =
    [
        new("POSITION", 0, RHIVertexFormat.Float3, 0, Location: 0),
        new("NORMAL", 0, RHIVertexFormat.Float3, 12, Location: 1),
        new("TEXCOORD", 0, RHIVertexFormat.Float2, 24, Location: 2),
        new("TANGENT", 0, RHIVertexFormat.Float4, 32, Location: 3),
        new("BLENDINDICES", 0, RHIVertexFormat.UInt4, 48, Location: 4),
        new("BLENDWEIGHT", 0, RHIVertexFormat.Float4, 64, Location: 5),
        new("COLOR", 0, RHIVertexFormat.Float4, 80, Location: 6),
        new("TEXCOORD", 1, RHIVertexFormat.Float2, 96, Location: 7)
    ];

    private static readonly RHIFormat[] ForwardMainFormats =
    [
        RHIFormat.R16G16B16A16_Float,
        RHIFormat.R16G16_Float,
        RHIFormat.R16G16B16A16_Float,
        RHIFormat.R16G16B16A16_Float
    ];

    internal static readonly RHIFormat[] GBufferFormats =
    [
        .. ForwardMainFormats,
        RHIFormat.R16G16B16A16_Float,
        RHIFormat.R16G16B16A16_Float,
        RHIFormat.R16G16B16A16_Float
    ];

    private static readonly RHIFormat[] TransparentFormats =
    [
        RHIFormat.R16G16B16A16_Float
    ];

    private static readonly RHIFormat[] DepthPrePassFormats = [RHIFormat.R32_Float];

    private static readonly RHIFormat[] RsmFormats =
    [
        RHIFormat.R8G8B8A8_UNorm,
        RHIFormat.R8G8B8A8_UNorm,
        RHIFormat.R16G16B16A16_Float
    ];

    private readonly IRHIDevice _device;
    private readonly ShaderVariantCache _shaderCache;
    private readonly Func<ushort, ShaderAsset?> _assetLookup;
    private Dictionary<PipelineVariantKey, RHIPipelineHandle> _pipelines = new();
    private readonly List<string> _lastReloadErrors = new();
    internal uint SampleCount { get; set; } = 1;

    /// <summary>
    /// Gets the total number of GPU pipelines created by this cache across its lifetime.
    /// </summary>
    public int CreatedCount { get; private set; }

    /// <summary>
    /// Gets the total number of cache misses observed by <see cref="Get"/>.
    /// </summary>
    public int MissCount { get; private set; }

    /// <summary>
    /// Gets the monotonically increasing reload generation counter.
    /// </summary>
    public int Generation { get; private set; }

    /// <summary>
    /// Gets the compilation errors recorded by the most recent <see cref="Reload"/> or <see cref="InvalidateShader"/> attempt, or empty if the reload succeeded.
    /// </summary>
    public IReadOnlyList<string> LastReloadErrors => _lastReloadErrors;

    /// <summary>
    /// Gets the first compilation error message from the most recent reload or invalidation attempt, or <see langword="null"/> if it succeeded.
    /// </summary>
    public string? LastReloadError { get; private set; }

    /// <summary>
    /// Returns the pipeline variants currently cached for a registered typed surface, with each key's pass,
    /// normalized feature flags, shading model, and render-target layout explained.
    /// </summary>
    /// <remarks>
    /// This allocates a snapshot and is intended for on-demand developer diagnostics, not the render loop.
    /// </remarks>
    /// <param name="asset">The registered surface shader asset.</param>
    /// <returns>An immutable snapshot of cached variants for that asset ID.</returns>
    /// <exception cref="ArgumentException"><paramref name="asset"/> is not a registered typed surface shader.</exception>
    /// <exception cref="InvalidOperationException">The asset's surface metadata is missing or no longer matches its registered identity.</exception>
    public IReadOnlyList<ShaderSurfaceVariantDiagnostic> GetCachedSurfaceVariants(ShaderAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (asset.SurfaceReference is not { } surface)
        {
            throw new ArgumentException("Cached surface variants require a registered typed surface asset.", nameof(asset));
        }

        ShaderAsset? registeredAsset = _assetLookup(asset.Id);
        if (registeredAsset is null || registeredAsset.SurfaceReference != surface)
        {
            throw new InvalidOperationException(
                $"Shader asset '{asset.Name}' ({asset.Id}) does not match the registered surface identity.");
        }

        if (asset.SurfaceDescriptor is not { } descriptor)
        {
            throw new InvalidOperationException($"Shader asset '{asset.Name}' has no typed surface descriptor.");
        }

        List<ShaderSurfaceVariantDiagnostic> variants = [];
        foreach (PipelineVariantKey key in _pipelines.Keys)
        {
            if (key.ShaderId != asset.Id)
            {
                continue;
            }

            string reason = string.Format(
                CultureInfo.InvariantCulture,
                "Cached for surface '{0:D}/{1:D}' because the active key selects {2} with normalized feature flags {3}, shading model {4}, target layout {5}, surface parameter layout version {6}, and render state 0x{7:X8}.",
                surface.ContractAssetId,
                surface.SurfaceId,
                key.Pass,
                key.Permutation.FeatureFlags,
                key.Permutation.ShadingModelId,
                key.TargetLayoutId,
                descriptor.LayoutVersion,
                key.State.Packed);
            variants.Add(new ShaderSurfaceVariantDiagnostic(key, reason));
        }

        return variants.Count == 0 ? Array.Empty<ShaderSurfaceVariantDiagnostic>() : Array.AsReadOnly(variants.ToArray());
    }

    internal void RecordReloadError(string error)
    {
        _lastReloadErrors.Clear();
        _lastReloadErrors.Add(error);
        LastReloadError = error;
    }

    /// <summary>
    /// Initializes a new <see cref="PipelineVariantCache"/>.
    /// </summary>
    public PipelineVariantCache(
        IRHIDevice device,
        ShaderVariantCache shaderCache,
        Func<ushort, ShaderAsset?> assetLookup)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        _shaderCache = shaderCache ?? throw new ArgumentNullException(nameof(shaderCache));
        _assetLookup = assetLookup ?? throw new ArgumentNullException(nameof(assetLookup));
    }

    internal static bool IsMeshShaderCompatible(ShaderAsset asset) =>
        asset.MaxDisplacement <= 0f && !asset.HasCoverage && !asset.HasEvaluator && !asset.HasLightEvaluator && !asset.HasSurfaceLighting;

    /// <summary>
    /// Looks up a compiled pipeline handle with zero managed allocations on a cache hit, compiling and inserting on a miss.
    /// </summary>
    public RHIPipelineHandle Get(in PipelineVariantKey key)
    {
        ref RHIPipelineHandle existing = ref CollectionsMarshal.GetValueRefOrNullRef(_pipelines, key);
        if (!System.Runtime.CompilerServices.Unsafe.IsNullRef(ref existing))
        {
            return existing;
        }

        MissCount++;
        RHIPipelineHandle created = CreatePipeline(in key, useCache: true);
        _pipelines[key] = created;
        return created;
    }

    /// <summary>
    /// Precompiles the specified pipeline keys ahead of the frame loop so steady-state draws incur zero cache misses.
    /// </summary>
    public void Warmup(ReadOnlySpan<PipelineVariantKey> keys)
    {
        for (int i = 0; i < keys.Length; i++)
        {
            _ = Get(in keys[i]);
        }
    }

    /// <summary>
    /// Recompiles every live pipeline key into a staging map, keeping all existing pipelines intact if any compilation fails.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Hot-reload intentionally captures any shader/pipeline compilation failure so previous pipelines remain active.")]
    public bool Reload()
    {
        Generation++;
        _lastReloadErrors.Clear();
        LastReloadError = null;
        Dictionary<ShaderVariantKey, HashSet<string>> dependencySnapshot = _shaderCache.CaptureDependencyState();

        if (_pipelines.Count == 0)
        {
            _shaderCache.Clear();
            return true;
        }

        var staged = new Dictionary<PipelineVariantKey, RHIPipelineHandle>(_pipelines.Count);
        foreach (var kv in _pipelines)
        {
            try
            {
                staged[kv.Key] = CreatePipeline(kv.Key, useCache: false);
            }
            catch (Exception ex)
            {
                _lastReloadErrors.Add($"[{kv.Key.ShaderId}/{kv.Key.Pass}] {ex.Message}");
            }
        }

        if (_lastReloadErrors.Count > 0)
        {
            LastReloadError = _lastReloadErrors[0];
            foreach (var handle in staged.Values)
            {
                if (handle.IsValid)
                {
                    _device.DestroyPipeline(handle);
                }
            }
            _shaderCache.RestoreDependencyState(dependencySnapshot);
            return false;
        }

        var oldPipelines = _pipelines;
        _pipelines = staged;
        _shaderCache.CommitReload(CollectStageKeys(staged.Keys));

        foreach (var handle in oldPipelines.Values)
        {
            if (handle.IsValid)
            {
                _device.DestroyPipeline(handle);
            }
        }

        return true;
    }

    /// <summary>
    /// Recompiles and atomically swaps only the cached pipeline variants belonging to <paramref name="shaderId"/>,
    /// leaving unrelated pipelines untouched and retaining the last-known-good pipelines if compilation fails.
    /// </summary>
    /// <param name="shaderId">The numeric identifier of the shader whose variants should be invalidated and rebuilt.</param>
    /// <returns>The number of pipeline variants swapped, or zero if none matched or if compilation failed.</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Hot-reload intentionally captures any shader/pipeline compilation failure so previous pipelines remain active.")]
    public int InvalidateShader(ushort shaderId)
    {
        Generation++;
        _lastReloadErrors.Clear();
        LastReloadError = null;
        Dictionary<ShaderVariantKey, HashSet<string>> dependencySnapshot = _shaderCache.CaptureDependencyState();

        List<PipelineVariantKey>? matchingKeys = null;
        foreach (var key in _pipelines.Keys)
        {
            if (key.ShaderId == shaderId)
            {
                matchingKeys ??= new List<PipelineVariantKey>();
                matchingKeys.Add(key);
            }
        }

        if (matchingKeys is null)
        {
            _shaderCache.InvalidateShader(shaderId);
            return 0;
        }

        var staged = new Dictionary<PipelineVariantKey, RHIPipelineHandle>(matchingKeys.Count);
        for (int i = 0; i < matchingKeys.Count; i++)
        {
            PipelineVariantKey key = matchingKeys[i];
            try
            {
                staged[key] = CreatePipeline(in key, useCache: false);
            }
            catch (Exception ex)
            {
                _lastReloadErrors.Add($"[{key.ShaderId}/{key.Pass}] {ex.Message}");
            }
        }

        if (_lastReloadErrors.Count > 0)
        {
            LastReloadError = _lastReloadErrors[0];
            foreach (var handle in staged.Values)
            {
                if (handle.IsValid)
                {
                    _device.DestroyPipeline(handle);
                }
            }
            _shaderCache.RestoreDependencyState(dependencySnapshot);
            return 0;
        }

        Dictionary<PipelineVariantKey, RHIPipelineHandle> oldPipelines = _pipelines;
        var replacements = new Dictionary<PipelineVariantKey, RHIPipelineHandle>(oldPipelines);
        foreach (var kv in staged)
        {
            replacements[kv.Key] = kv.Value;
        }
        _pipelines = replacements;
        _shaderCache.CommitShaderInvalidation(shaderId, CollectStageKeys(staged.Keys));

        foreach (PipelineVariantKey key in staged.Keys)
        {
            RHIPipelineHandle oldHandle = oldPipelines[key];
            if (oldHandle.IsValid)
            {
                _device.DestroyPipeline(oldHandle);
            }
        }

        return staged.Count;
    }

    /// <summary>
    /// Rebuilds only cached pipeline variants whose preprocessed stages use one of the changed logical source paths.
    /// Compiled variants and pipelines remain untouched if any staged pipeline fails.
    /// </summary>
    /// <param name="logicalPaths">The changed logical shader source paths.</param>
    /// <returns>The number of pipeline variants swapped, or zero when no pipeline matched or staging failed.</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Hot-reload intentionally captures shader or pipeline compilation failures so previous pipelines remain active.")]
    public int InvalidateDependencies(IEnumerable<string> logicalPaths)
    {
        ArgumentNullException.ThrowIfNull(logicalPaths);
        var changedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in logicalPaths)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            changedPaths.Add(EmbeddedShaderSourceProvider.NormalizePath(path));
        }

        Generation++;
        _lastReloadErrors.Clear();
        LastReloadError = null;
        if (changedPaths.Count == 0)
        {
            return 0;
        }

        Dictionary<ShaderVariantKey, HashSet<string>> dependencySnapshot = _shaderCache.CaptureDependencyState();
        List<PipelineVariantKey>? matchingKeys = null;
        foreach (PipelineVariantKey key in _pipelines.Keys)
        {
            if (UsesAnyDependency(key, changedPaths))
            {
                matchingKeys ??= new List<PipelineVariantKey>();
                matchingKeys.Add(key);
            }
        }

        if (matchingKeys is null)
        {
            _shaderCache.InvalidateDependencies(changedPaths);
            return 0;
        }

        var staged = new Dictionary<PipelineVariantKey, RHIPipelineHandle>(matchingKeys.Count);
        for (int i = 0; i < matchingKeys.Count; i++)
        {
            PipelineVariantKey key = matchingKeys[i];
            try
            {
                staged[key] = CreatePipeline(in key, useCache: false);
            }
            catch (Exception ex)
            {
                _lastReloadErrors.Add($"[{key.ShaderId}/{key.Pass}] {ex.Message}");
            }
        }

        if (_lastReloadErrors.Count > 0)
        {
            LastReloadError = _lastReloadErrors[0];
            foreach (RHIPipelineHandle handle in staged.Values)
            {
                if (handle.IsValid)
                {
                    _device.DestroyPipeline(handle);
                }
            }

            _shaderCache.RestoreDependencyState(dependencySnapshot);
            return 0;
        }

        Dictionary<PipelineVariantKey, RHIPipelineHandle> oldPipelines = _pipelines;
        var replacements = new Dictionary<PipelineVariantKey, RHIPipelineHandle>(oldPipelines);
        foreach (var entry in staged)
        {
            replacements[entry.Key] = entry.Value;
        }
        _pipelines = replacements;
        _shaderCache.CommitDependencyInvalidation(
            changedPaths,
            dependencySnapshot,
            CollectStageKeys(staged.Keys));

        foreach (PipelineVariantKey key in staged.Keys)
        {
            RHIPipelineHandle oldHandle = oldPipelines[key];
            if (oldHandle.IsValid)
            {
                _device.DestroyPipeline(oldHandle);
            }
        }

        return staged.Count;
    }

    /// <summary>
    /// Destroys all cached GPU pipelines and clears the cache.
    /// </summary>
    public void Clear()
    {
        foreach (var handle in _pipelines.Values)
        {
            if (handle.IsValid)
            {
                _device.DestroyPipeline(handle);
            }
        }
        _pipelines.Clear();
    }

    private RHIPipelineHandle CreatePipeline(in PipelineVariantKey key, bool useCache)
    {
        ShaderAsset asset = _assetLookup(key.ShaderId)
            ?? throw new InvalidOperationException($"ShaderAsset id {key.ShaderId} is not registered.");
        ShaderPassSource pass = asset.GetPass(key.Pass)
            ?? throw new InvalidOperationException($"ShaderAsset '{asset.Name}' does not define pass '{key.Pass}'.");

        (RHIFormat[] colorFormats, RHIFormat depthFormat) = ResolveTargetFormats(key.TargetLayoutId);

        ShaderStageRequest[] linkedStages = ShaderProgramLinker.ResolveStages(key.Pass, pass, in key.Permutation);
        if (FindStage(linkedStages, ShaderStage.Mesh) is { } mesh)
        {
            if (!IsMeshShaderCompatible(asset))
            {
                throw new NotSupportedException(
                    $"Mesh-shader pass '{asset.Name}/{key.Pass}' cannot evaluate vertex modifiers or material coverage.");
            }

            ShaderStageRequest? amplification = FindStage(linkedStages, ShaderStage.Amplification);
            ShaderStageRequest? pixel = FindStage(linkedStages, ShaderStage.Pixel);
            byte[] asBytes = amplification is { } asRequest
                ? CompileStage(key, asRequest.Stage, useCache)
                : Array.Empty<byte>();
            byte[] msBytes = CompileStage(key, mesh.Stage, useCache);
            byte[] meshPsBytes = pixel is { } psRequest
                ? CompileStage(key, psRequest.Stage, useCache)
                : Array.Empty<byte>();
            var meshDesc = new RHIMeshPipelineDesc
            {
                AmplificationShaderBytecode = asBytes,
                MeshShaderBytecode = msBytes,
                PixelShaderBytecode = meshPsBytes,
                ColorTargetFormats = colorFormats,
                DepthTargetFormat = depthFormat,
                CullMode = key.State.CullMode,
                BlendMode = key.State.BlendMode,
                DepthMode = key.State.DepthMode,
                Stencil = key.State.ToStencilDesc(),
                ColorWriteEnabled = key.State.ColorWriteEnabled,
                AmplificationEntryPoint = amplification?.EntryPoint ?? string.Empty,
                MeshEntryPoint = mesh.EntryPoint,
                PixelEntryPoint = pixel?.EntryPoint ?? string.Empty,
                DebugName = $"{asset.Name}_{key.Pass}_{key.Permutation.Features:X}"
            };

            CreatedCount++;
            return _device.CreateMeshPipeline(meshDesc);
        }

        ShaderStageRequest vertex = FindStage(linkedStages, ShaderStage.Vertex)
            ?? throw new InvalidOperationException($"Shader pass '{key.Pass}' has no linked vertex stage.");
        ShaderStageRequest? fragment = FindStage(linkedStages, ShaderStage.Pixel);
        byte[] vsBytes = CompileStage(key, vertex.Stage, useCache);
        byte[] psBytes = fragment is { } pixelRequest
            ? CompileStage(key, pixelRequest.Stage, useCache)
            : Array.Empty<byte>();
        var desc = new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = vsBytes,
            PixelShaderBytecode = psBytes,
            VertexLayout = StandardVertexLayout,
            VertexStrideBytes = (uint)Unsafe.SizeOf<AibouVertex>(),
            ColorTargetFormats = colorFormats,
            SampleCount = key.TargetLayoutId is TargetLayoutForwardMain or TargetLayoutTransparent ? SampleCount : 1,
            DepthTargetFormat = depthFormat,
            CullMode = key.State.CullMode,
            BlendMode = key.State.BlendMode,
            DepthMode = key.State.DepthMode,
            Stencil = key.State.ToStencilDesc(),
            ColorWriteEnabled = key.State.ColorWriteEnabled,
            Topology = key.State.Topology,
            BindingModel = RHIBindingModel.Main,
            VertexEntryPoint = vertex.EntryPoint,
            PixelEntryPoint = fragment?.EntryPoint ?? string.Empty,
            DebugName = $"{asset.Name}_{key.Pass}_{key.Permutation.Features:X}"
        };

        CreatedCount++;
        return _device.CreateGraphicsPipeline(desc);
    }

    private bool UsesAnyDependency(PipelineVariantKey key, IReadOnlySet<string> logicalPaths)
    {
        ShaderAsset asset = _assetLookup(key.ShaderId)
            ?? throw new InvalidOperationException($"ShaderAsset id {key.ShaderId} is not registered.");
        ShaderPassSource pass = asset.GetPass(key.Pass)
            ?? throw new InvalidOperationException($"ShaderAsset '{asset.Name}' does not define pass '{key.Pass}'.");
        ShaderStageRequest[] stages = ShaderProgramLinker.ResolveStages(key.Pass, pass, in key.Permutation);
        for (int i = 0; i < stages.Length; i++)
        {
            var variant = new ShaderVariantKey(key.ShaderId, key.Pass, stages[i].Stage, key.Permutation);
            if (_shaderCache.UsesDependency(variant, logicalPaths))
            {
                return true;
            }
        }

        return false;
    }

    private HashSet<ShaderVariantKey> CollectStageKeys(IEnumerable<PipelineVariantKey> pipelineKeys)
    {
        var stageKeys = new HashSet<ShaderVariantKey>();
        foreach (PipelineVariantKey key in pipelineKeys)
        {
            ShaderAsset asset = _assetLookup(key.ShaderId)
                ?? throw new InvalidOperationException($"ShaderAsset id {key.ShaderId} is not registered.");
            ShaderPassSource pass = asset.GetPass(key.Pass)
                ?? throw new InvalidOperationException($"ShaderAsset '{asset.Name}' does not define pass '{key.Pass}'.");
            ShaderStageRequest[] stages = ShaderProgramLinker.ResolveStages(key.Pass, pass, in key.Permutation);
            for (int i = 0; i < stages.Length; i++)
            {
                stageKeys.Add(new ShaderVariantKey(key.ShaderId, key.Pass, stages[i].Stage, key.Permutation));
            }
        }

        return stageKeys;
    }

    private byte[] CompileStage(PipelineVariantKey pipeline, ShaderStage stage, bool useCache)
    {
        ShaderVariantKey key = new(pipeline.ShaderId, pipeline.Pass, stage, pipeline.Permutation);
        return useCache ? _shaderCache.GetOrCompile(in key) : _shaderCache.CompileFresh(in key);
    }

    private static ShaderStageRequest? FindStage(ReadOnlySpan<ShaderStageRequest> stages, ShaderStage stage)
    {
        for (int i = 0; i < stages.Length; i++)
        {
            if (stages[i].Stage == stage)
            {
                return stages[i];
            }
        }

        return null;
    }

    private static (RHIFormat[] ColorFormats, RHIFormat DepthFormat) ResolveTargetFormats(byte targetLayoutId) => targetLayoutId switch
    {
        TargetLayoutForwardMain => (ForwardMainFormats, RHIFormat.D24_UNorm_S8_UInt),
        TargetLayoutGBuffer => (GBufferFormats, RHIFormat.D24_UNorm_S8_UInt),
        TargetLayoutTransparent => (TransparentFormats, RHIFormat.D24_UNorm_S8_UInt),
        TargetLayoutShadowCaster => (Array.Empty<RHIFormat>(), RHIFormat.D32_Float),
        TargetLayoutRsmCaster => (RsmFormats, RHIFormat.D32_Float),
        TargetLayoutOutline => (ForwardMainFormats, RHIFormat.D24_UNorm_S8_UInt),
        TargetLayoutDepthPrePass => (DepthPrePassFormats, RHIFormat.D24_UNorm_S8_UInt),
        _ => (ForwardMainFormats, RHIFormat.D24_UNorm_S8_UInt)
    };
}
