using System.Text;
using Aibou.Rhi;
using Aibou.Rhi.Shaders.Graph;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Central registry of modular <see cref="ShaderAsset"/> definitions, source providers, preprocessor, and shader/pipeline variant caches.
/// </summary>
public sealed class ShaderLibrary
{
    /// <summary>
    /// Built-in PBR metallic-roughness shader template name.
    /// </summary>
    public const string StandardTemplateName = "Aibou/Standard";

    /// <summary>
    /// Built-in stylized MToon shader template name.
    /// </summary>
    public const string MToonTemplateName = "Aibou/MToon";

    /// <summary>
    /// Built-in unlit shader template name.
    /// </summary>
    public const string UnlitTemplateName = "Aibou/Unlit";

    private readonly Dictionary<ushort, ShaderAsset> _assetsById = new();
    private readonly Dictionary<string, ShaderAsset> _assetsByName = new(StringComparer.OrdinalIgnoreCase);
    private ushort _nextShaderId = 1;
    private readonly IShaderGraphEmitter? _graphEmitter;
    internal IShaderGraphEmitter? GraphEmitter => _graphEmitter;
    private readonly bool _isPackagedArchive;

    /// <summary>
    /// Gets the in-memory source override provider positioned at the top of the resolution chain.
    /// </summary>
    public InMemoryShaderSourceProvider InMemorySources { get; }

    /// <summary>
    /// Gets the built-in generated shader source provider, or <see langword="null"/> when created with <c>includeBuiltInShaders: false</c>.
    /// Pass this instance to <see cref="CompositeShaderSourceProvider.Remove"/> to disable built-in shader fallback at runtime.
    /// </summary>
    public IShaderSourceProvider? BuiltInSources { get; }

    /// <summary>
    /// Gets the composite source provider used by the preprocessor.
    /// </summary>
    public CompositeShaderSourceProvider SourceProvider { get; }

    /// <summary>
    /// Gets the shared HLSL/WGSL shader preprocessor.
    /// </summary>
    public ShaderPreprocessor Preprocessor { get; }

    /// <summary>
    /// Gets the compiled shader stage variant cache.
    /// </summary>
    public ShaderVariantCache VariantCache { get; }

    /// <summary>
    /// Gets the compiled GPU pipeline state object variant cache.
    /// </summary>
    public PipelineVariantCache Pipelines { get; }

    /// <summary>
    /// Initializes a new <see cref="ShaderLibrary"/> and optionally registers the built-in <c>Standard</c>, <c>MToon</c>, and <c>Unlit</c> shader assets.
    /// </summary>
    /// <param name="device">The active graphics device.</param>
    /// <param name="compiler">The active backend shader compiler.</param>
    /// <param name="extraProvider">An optional source override provider.</param>
    /// <param name="includeBuiltInShaders">Whether to register built-in sources and graph assets.</param>
    /// <param name="graphEmitter">The active RHI backend's graph emitter, required when built-in shaders are enabled.</param>
    public ShaderLibrary(
        IRhiDevice device,
        IShaderCompiler compiler,
        IShaderSourceProvider? extraProvider = null,
        bool includeBuiltInShaders = true,
        IShaderGraphEmitter? graphEmitter = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(compiler);
        _isPackagedArchive = compiler is ShaderVariantArchive { IsPackaged: true };
        if (includeBuiltInShaders && graphEmitter is null)
        {
            throw new ArgumentNullException(nameof(graphEmitter), "Built-in shader graphs require the active RHI backend's graph emitter.");
        }

        _graphEmitter = graphEmitter;

        InMemorySources = new InMemoryShaderSourceProvider();
        SourceProvider = new CompositeShaderSourceProvider(InMemorySources);
        if (extraProvider is not null)
        {
            SourceProvider.Append(extraProvider);
        }

        if (includeBuiltInShaders)
        {
            BuiltInSources = new Aibou.Shaders.Generated.GeneratedShaderSourceProvider();
            SourceProvider.Append(BuiltInSources);
        }

        Preprocessor = new ShaderPreprocessor(SourceProvider);
        VariantCache = new ShaderVariantCache(compiler, Preprocessor, SourceProvider, GetAsset, device);
        Pipelines = new PipelineVariantCache(device, VariantCache, GetAsset);

        if (includeBuiltInShaders)
        {
            RegisterShaderGraphCore(BuiltInShaderGraphs.StandardPbr(), ShadingModelId.Pbr, null, allowRuntimeOnly: true);
            RegisterShaderGraphCore(BuiltInShaderGraphs.MToon(), ShadingModelId.MToon, null, allowRuntimeOnly: true);
            RegisterShaderGraphCore(BuiltInShaderGraphs.Unlit(), ShadingModelId.Unlit, null, allowRuntimeOnly: true);
        }
    }

    /// <summary>
    /// Compiles <paramref name="graph"/> with <see cref="ShaderGraphCompiler"/> and registers the result as a surface-based
    /// <see cref="ShaderAsset"/> named <see cref="ShaderGraph.Name"/>, backed by the standard forward, transparent, shadow, and RSM passes.
    /// </summary>
    /// <param name="graph">The validated shader graph that defines the surface.</param>
    /// <param name="defaultShadingModel">The lighting model applied to the surface output.</param>
    /// <param name="supportedFeatures">The feature flags supported by the shader, or <see langword="null"/> to use the built-in set.</param>
    /// <returns>
    /// The registered <see cref="ShaderAsset"/>. When a shader with the same name is already registered, the existing asset is returned
    /// if it was generated from a graph with the same <see cref="ShaderGraph.ContentHash"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="graph"/> is <see langword="null"/>.</exception>
    /// <exception cref="ShaderGraphException"><paramref name="graph"/> fails type checking.</exception>
    /// <exception cref="ShaderGraphAssetException">A runtime-only graph is registered against a packaged shader archive; pass a bounded <see cref="ShaderGraphAsset"/> instead.</exception>
    /// <exception cref="InvalidOperationException">A different shader with the same name is already registered.</exception>
    /// <remarks>
    /// Generated sources are stored in <see cref="InMemorySources"/> at paths resolved internally from the logical path returned by
    /// <see cref="GetGeneratedSurfacePath(string)"/>.
    /// </remarks>
    public ShaderAsset RegisterShaderGraph(
        ShaderGraph graph,
        ShadingModelId defaultShadingModel = ShadingModelId.Pbr,
        ShaderFeatureFlags? supportedFeatures = null)
    {
        return RegisterShaderGraphCore(graph, defaultShadingModel, supportedFeatures, allowRuntimeOnly: false);
    }

    private ShaderAsset RegisterShaderGraphCore(
        ShaderGraph graph,
        ShadingModelId defaultShadingModel,
        ShaderFeatureFlags? supportedFeatures,
        bool allowRuntimeOnly)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if (_isPackagedArchive && !allowRuntimeOnly)
        {
            throw new ShaderGraphAssetException(
                "AIBOU_GRAPH_RUNTIME_ONLY",
                $"AIBOU_GRAPH_RUNTIME_ONLY: Shader graph '{graph.Name}' was constructed only at runtime and cannot be registered against a packaged shader archive. " +
                "Serialize it as a bounded .aibougraph asset and register it with RegisterShaderGraph(ShaderGraphAsset), then recook and republish.");
        }

        if (graph.HasCustomLighting)
        {
            defaultShadingModel = ShadingModelId.Custom;
        }

        if (_assetsByName.TryGetValue(graph.Name, out ShaderAsset? existing))
        {
            if (existing.Graph is not null && existing.Graph.ContentHash == graph.ContentHash)
            {
                return existing;
            }

            throw new InvalidOperationException($"A different shader named '{graph.Name}' is already registered.");
        }

        ShaderGraphCompilation compilation = ShaderGraphCompiler.Compile(graph,
            _graphEmitter ?? throw new InvalidOperationException("A backend shader graph emitter is required to register shader graphs."));
        string surfacePath = GetGeneratedSurfacePath(graph.Name);
        string hlslPath = ResolveSurfacePath(surfacePath, wgsl: false);
        string wgslPath = ResolveSurfacePath(surfacePath, wgsl: true);
        if (compilation.Hlsl.Length > 0)
        {
            InMemorySources.SetSource(hlslPath, compilation.Hlsl);
        }

        if (compilation.Wgsl.Length > 0)
        {
            InMemorySources.SetSource(wgslPath, compilation.Wgsl);
        }

        ShaderAsset asset = RegisterBuiltInSurfaceShader(
            graph.Name,
            defaultShadingModel,
            surfacePath,
            supportedFeatures ?? BuiltInMaterialShaderPassFactory.SupportedFeatures);
        asset.GraphCompilation = compilation;
        return asset;
    }

    /// <summary>
    /// Registers a bounded graph asset as a shader surface while retaining its stable content identity and dependencies.
    /// </summary>
    /// <param name="asset">The serializable graph asset.</param>
    /// <param name="defaultShadingModel">The lighting model applied to the surface output.</param>
    /// <param name="supportedFeatures">The feature flags supported by the shader, or <see langword="null"/> to use the built-in set.</param>
    /// <returns>The registered shader asset associated with <paramref name="asset"/>.</returns>
    /// <remarks>Unlike the raw graph overload, this bounded asset overload is valid with a packaged shader archive.</remarks>
    public ShaderAsset RegisterShaderGraph(
        ShaderGraphAsset asset,
        ShadingModelId defaultShadingModel = ShadingModelId.Pbr,
        ShaderFeatureFlags? supportedFeatures = null)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ShaderAsset shader = RegisterShaderGraphCore(asset.Graph, defaultShadingModel, supportedFeatures, allowRuntimeOnly: true);
        if (shader.GraphAsset is not null
            && !string.Equals(shader.GraphAsset.AssetId, asset.AssetId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Shader graph '{asset.Graph.Name}' is already registered from asset '{shader.GraphAsset.AssetId}'.");
        }

        shader.GraphAsset = asset;
        return shader;
    }

    /// <summary>
    /// Updates an already-registered shader graph in place, preserving its numeric shader identifier,
    /// regenerating its backend surface source, and transactionally rebuilding pipelines that depend on the surface.
    /// </summary>
    /// <param name="graph">The updated shader graph whose <see cref="ShaderGraph.Name"/> matches an existing shader.</param>
    /// <returns>
    /// <see langword="true"/> when the shader graph was compiled and its pipeline variants were swapped cleanly;
    /// <see langword="false"/> if no shader with that name is registered, its material parameter layout is incompatible,
    /// or compilation failed (in which case the last-known-good shader, metadata, and pipelines remain active).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="graph"/> is <see langword="null"/>.</exception>
    public bool UpdateShaderGraph(ShaderGraph graph)
    {
        return UpdateShaderGraphCore(graph, suppliedAsset: null);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Hot-reload intentionally captures graph compilation errors and preserves the previous shader state.")]
    private bool UpdateShaderGraphCore(ShaderGraph graph, ShaderGraphAsset? suppliedAsset)
    {
        ArgumentNullException.ThrowIfNull(graph);

        if (!_assetsByName.TryGetValue(graph.Name, out ShaderAsset? existing))
        {
            return false;
        }

        if (existing.Graph is { } previousGraph && previousGraph.Domain != graph.Domain)
        {
            Pipelines.RecordReloadError($"AIBOU_GRAPH_DOMAIN_INCOMPATIBLE: Cannot change '{graph.Name}' from {previousGraph.Domain} to {graph.Domain} in place.");
            return false;
        }

        if (existing.Graph is { } currentGraph
            && !HasCompatibleParameterLayout(currentGraph.Parameters, graph.Parameters, out string layoutError))
        {
            Pipelines.RecordReloadError($"AIBOU_GRAPH_LAYOUT_INCOMPATIBLE: {layoutError}");
            return false;
        }

        if (_graphEmitter is null)
        {
            Pipelines.RecordReloadError($"Cannot update shader graph '{graph.Name}' without an active shader graph emitter.");
            return false;
        }

        ShaderGraphAsset? prevGraphAsset = existing.GraphAsset;
        ShaderGraphCompilation compilation;
        ShaderGraphAsset? updatedGraphAsset = null;
        try
        {
            if (suppliedAsset is not null)
            {
                updatedGraphAsset = suppliedAsset;
            }
            else if (existing.GraphAsset is { } currentAsset)
            {
                updatedGraphAsset = ShaderGraphAsset.Create(
                    currentAsset.AssetId,
                    graph,
                    currentAsset.Dependencies,
                    currentAsset.LogicalPath);
            }

            compilation = ShaderGraphCompiler.Compile(graph, _graphEmitter);
        }
        catch (Exception ex)
        {
            Pipelines.RecordReloadError($"[{graph.Name}] {ex.Message}");
            return false;
        }

        string surfacePath = GetGeneratedSurfacePath(graph.Name);
        string primaryPath = ResolveSurfacePath(surfacePath, wgsl: false);
        string secondaryPath = ResolveSurfacePath(surfacePath, wgsl: true);

        bool hadPrimary = InMemorySources.TryReadSource(primaryPath, out string? prevPrimary);
        bool hadSecondary = InMemorySources.TryReadSource(secondaryPath, out string? prevSecondary);
        ShaderGraphCompilation? prevCompilation = existing.GraphCompilation;

        if (compilation.Hlsl.Length > 0)
        {
            InMemorySources.SetSource(primaryPath, compilation.Hlsl);
        }

        if (compilation.Wgsl.Length > 0)
        {
            InMemorySources.SetSource(secondaryPath, compilation.Wgsl);
        }

        existing.GraphCompilation = compilation;
        if (updatedGraphAsset is not null)
        {
            existing.GraphAsset = updatedGraphAsset;
        }

        _ = Pipelines.InvalidateDependencies([primaryPath, secondaryPath]);
        if (Pipelines.LastReloadError is not null)
        {
            if (hadPrimary && prevPrimary is not null)
            {
                InMemorySources.SetSource(primaryPath, prevPrimary);
            }
            else
            {
                InMemorySources.RemoveSource(primaryPath);
            }

            if (hadSecondary && prevSecondary is not null)
            {
                InMemorySources.SetSource(secondaryPath, prevSecondary);
            }
            else
            {
                InMemorySources.RemoveSource(secondaryPath);
            }

            existing.GraphCompilation = prevCompilation;
            existing.GraphAsset = prevGraphAsset;
            return false;
        }

        return true;
    }

    /// <summary>
    /// Updates an already-registered shader graph from its bounded asset definition while preserving the asset identity and replacing dependencies atomically.
    /// </summary>
    /// <param name="asset">The updated graph asset.</param>
    /// <returns><see langword="true"/> when compilation and pipeline replacement succeed; otherwise the active shader and asset dependencies are retained.</returns>
    public bool UpdateShaderGraph(ShaderGraphAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (!_assetsByName.TryGetValue(asset.Graph.Name, out ShaderAsset? existing))
        {
            return false;
        }

        if (existing.GraphAsset is not null
            && !string.Equals(existing.GraphAsset.AssetId, asset.AssetId, StringComparison.Ordinal))
        {
            Pipelines.RecordReloadError(
                $"Shader graph '{asset.Graph.Name}' is registered from asset '{existing.GraphAsset.AssetId}', not '{asset.AssetId}'.");
            return false;
        }

        return UpdateShaderGraphCore(asset.Graph, asset);
    }

    /// <summary>
    /// Replaces an in-memory shader source and transactionally rebuilds cached pipelines that depend on it.
    /// </summary>
    /// <param name="logicalPath">The normalized logical shader source path, including its language prefix and extension.</param>
    /// <param name="source">The replacement source.</param>
    /// <param name="errors">Compilation errors when staging was rejected, or an empty list on success.</param>
    /// <returns><see langword="true"/> when the replacement was accepted and all affected pipelines were swapped.</returns>
    public bool TryReloadSource(string logicalPath, string source, out IReadOnlyList<string> errors)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalPath);
        ArgumentNullException.ThrowIfNull(source);
        string normalizedPath = EmbeddedShaderSourceProvider.NormalizePath(logicalPath);
        bool hadPrevious = InMemorySources.TryReadSource(normalizedPath, out string? previousSource);

        InMemorySources.SetSource(normalizedPath, source);
        _ = Pipelines.InvalidateDependencies([normalizedPath]);
        if (Pipelines.LastReloadError is not null)
        {
            RestoreSource(normalizedPath, hadPrevious, previousSource);
            errors = Pipelines.LastReloadErrors.ToArray();
            return false;
        }

        errors = Array.Empty<string>();
        return true;
    }

    /// <summary>
    /// Removes an in-memory shader source override and transactionally rebuilds pipelines that depend on it.
    /// </summary>
    /// <param name="logicalPath">The normalized logical shader source path, including its language prefix and extension.</param>
    /// <param name="errors">Compilation errors when staging was rejected, or an empty list on success.</param>
    /// <returns><see langword="true"/> when the removal was accepted and all affected pipelines were swapped.</returns>
    public bool TryRemoveSource(string logicalPath, out IReadOnlyList<string> errors)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalPath);
        string normalizedPath = EmbeddedShaderSourceProvider.NormalizePath(logicalPath);
        if (!InMemorySources.TryReadSource(normalizedPath, out string? previousSource))
        {
            errors = [$"No in-memory shader source override exists at '{normalizedPath}'."];
            return false;
        }

        _ = InMemorySources.RemoveSource(normalizedPath);
        _ = Pipelines.InvalidateDependencies([normalizedPath]);
        if (Pipelines.LastReloadError is not null)
        {
            RestoreSource(normalizedPath, hadPrevious: true, previousSource);
            errors = Pipelines.LastReloadErrors.ToArray();
            return false;
        }

        errors = Array.Empty<string>();
        return true;
    }

    /// <summary>
    /// Returns the language-neutral logical path for the surface generated from the shader graph named <paramref name="graphName"/>.
    /// </summary>
    /// <param name="graphName">The shader graph name.</param>
    /// <returns>An extensionless path of the form <c>Generated/&lt;name&gt;</c>.</returns>
    public static string GetGeneratedSurfacePath(string graphName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(graphName);
        var sb = new StringBuilder(graphName.Length + 32);
        sb.Append("Generated/");
        foreach (char c in graphName)
        {
            sb.Append(char.IsAsciiLetterOrDigit(c) ? c : '_');
        }

        return sb.ToString();
    }

    internal static string GetGeneratedSurfacePath(string graphName, bool wgsl) =>
        ResolveSurfacePath(GetGeneratedSurfacePath(graphName), wgsl);

    internal static string ResolveSurfacePath(string surfacePath, bool wgsl)
    {
        RhiShaderTarget target = wgsl ? RhiShaderTarget.Wgsl : RhiShaderTarget.Hlsl6_6;
        _ = ShaderSourcePathResolver.Resolve(surfacePath, target);
        return ShaderSourcePathResolver.Resolve($"{surfacePath}.surface", target);
    }

    /// <summary>
    /// Registers a surface-based <see cref="ShaderAsset"/> backed by the standard forward, transparent, shadow, and RSM passes.
    /// </summary>
    /// <param name="name">The unique shader name.</param>
    /// <param name="surfacePath">The language-neutral, extensionless source path for the surface include.</param>
    /// <param name="defaultShadingModel">The default shading model for the asset.</param>
    /// <param name="supportedFeatures">Features supported by the asset, or <see langword="null"/> to use built-in defaults.</param>
    internal ShaderAsset RegisterSurfaceShader(
        string name,
        string surfacePath,
        ShadingModelId defaultShadingModel = ShadingModelId.Pbr,
        ShaderFeatureFlags? supportedFeatures = null)
    {
        return RegisterBuiltInSurfaceShader(
            name,
            defaultShadingModel,
            surfacePath,
            supportedFeatures ?? BuiltInMaterialShaderPassFactory.SupportedFeatures);
    }

    /// <summary>
    /// Looks up a registered <see cref="ShaderAsset"/> by numeric identifier.
    /// </summary>
    public ShaderAsset? GetAsset(ushort id) =>
        _assetsById.TryGetValue(id, out ShaderAsset? asset) ? asset : null;

    /// <summary>
    /// Looks up a registered <see cref="ShaderAsset"/> by logical name.
    /// </summary>
    public ShaderAsset? FindByName(string name) =>
        !string.IsNullOrEmpty(name) && _assetsByName.TryGetValue(name, out ShaderAsset? asset) ? asset : null;

    /// <summary>
    /// Returns all currently registered shader assets.
    /// </summary>
    public IReadOnlyCollection<ShaderAsset> AllAssets => _assetsById.Values;

    private ShaderAsset RegisterBuiltInSurfaceShader(
        string name,
        ShadingModelId defaultShadingModel,
        string surfacePath,
        ShaderFeatureFlags supportedFeatures = default)
    {
        if (supportedFeatures == default)
        {
            supportedFeatures = BuiltInMaterialShaderPassFactory.SupportedFeatures;
        }

        if (_assetsByName.TryGetValue(name, out ShaderAsset? existing))
        {
            return existing;
        }

        ushort id = _nextShaderId++;
        var asset = new ShaderAsset(id, name, supportedFeatures, defaultShadingModel, surfacePath);
        BuiltInMaterialShaderPassFactory.ApplyTo(asset);

        _assetsById[id] = asset;
        _assetsByName[name] = asset;
        return asset;
    }

    private void RestoreSource(string logicalPath, bool hadPrevious, string? previousSource)
    {
        if (hadPrevious && previousSource is not null)
        {
            InMemorySources.SetSource(logicalPath, previousSource);
        }
        else
        {
            InMemorySources.RemoveSource(logicalPath);
        }
    }

    private static bool HasCompatibleParameterLayout(
        IReadOnlyList<ShaderGraphParameter> current,
        IReadOnlyList<ShaderGraphParameter> replacement,
        out string error)
    {
        if (current.Count != replacement.Count)
        {
            error = $"Graph update changes the material parameter/texture layout from {current.Count} entries to {replacement.Count}. " +
                "Keep existing parameter names, types, custom offsets, and texture slots stable; create a new shader asset for a different layout.";
            return false;
        }

        foreach (ShaderGraphParameter parameter in current)
        {
            ShaderGraphParameter? updated = null;
            for (int i = 0; i < replacement.Count; i++)
            {
                if (string.Equals(parameter.Name, replacement[i].Name, StringComparison.OrdinalIgnoreCase))
                {
                    updated = replacement[i];
                    break;
                }
            }

            if (updated is null)
            {
                error = $"Graph update removes material parameter '{parameter.Name}'. Keep existing parameter names stable or create a new shader asset.";
                return false;
            }

            if (parameter.ValueType != updated.ValueType
                || parameter.CustomOffset != updated.CustomOffset
                || parameter.TextureSlot != updated.TextureSlot)
            {
                error = $"Graph update changes the material binding for parameter '{parameter.Name}' " +
                    $"(type, custom offset, or texture slot). Keep the current layout stable or create a new shader asset.";
                return false;
            }
        }

        error = string.Empty;
        return true;
    }
}
