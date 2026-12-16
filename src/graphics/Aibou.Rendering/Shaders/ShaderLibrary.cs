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

    private const ShaderFeatureFlags BuiltInSupportedFeatures =
        ShaderFeatureFlags.Skinned |
        ShaderFeatureFlags.Morph |
        ShaderFeatureFlags.AlphaTest |
        ShaderFeatureFlags.DoubleSided |
        ShaderFeatureFlags.NormalMap |
        ShaderFeatureFlags.Emissive |
        ShaderFeatureFlags.MetalRoughTex;

    private readonly Dictionary<ushort, ShaderAsset> _assetsById = new();
    private readonly Dictionary<string, ShaderAsset> _assetsByName = new(StringComparer.OrdinalIgnoreCase);
    private ushort _nextShaderId = 1;
    private readonly IShaderGraphEmitter? _graphEmitter;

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
        VariantCache = new ShaderVariantCache(compiler, Preprocessor, SourceProvider, GetAsset, device.ShaderTarget);
        Pipelines = new PipelineVariantCache(device, VariantCache, GetAsset);

        if (includeBuiltInShaders)
        {
            RegisterShaderGraph(BuiltInShaderGraphs.StandardPbr(), ShadingModelId.Pbr);
            RegisterShaderGraph(BuiltInShaderGraphs.MToon(), ShadingModelId.MToon);
            RegisterShaderGraph(BuiltInShaderGraphs.Unlit(), ShadingModelId.Unlit);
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
    /// <exception cref="InvalidOperationException">A different shader with the same name is already registered.</exception>
    /// <remarks>
    /// The active backend's generated source is stored in <see cref="InMemorySources"/> at the path returned by
    /// <see cref="GetGeneratedSurfacePath(string, bool)"/>.
    /// </remarks>
    public ShaderAsset RegisterShaderGraph(
        ShaderGraph graph,
        ShadingModelId defaultShadingModel = ShadingModelId.Pbr,
        ShaderFeatureFlags? supportedFeatures = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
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
        string hlslPath = GetGeneratedSurfacePath(graph.Name, wgsl: false);
        string wgslPath = GetGeneratedSurfacePath(graph.Name, wgsl: true);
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
            hlslPath,
            wgslPath,
            supportedFeatures ?? BuiltInSupportedFeatures);
        asset.GraphCompilation = compilation;
        return asset;
    }

    /// <summary>
    /// Updates an already-registered shader graph in place, preserving its numeric shader identifier,
    /// regenerating its backend surface source, and invalidating only that shader's cached pipeline variants.
    /// </summary>
    /// <param name="graph">The updated shader graph whose <see cref="ShaderGraph.Name"/> matches an existing shader.</param>
    /// <returns>
    /// <see langword="true"/> when the shader graph was compiled and its pipeline variants were swapped cleanly;
    /// <see langword="false"/> if no shader with that name is registered or if compilation failed (in which case the last-known-good shader and pipelines remain active).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="graph"/> is <see langword="null"/>.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Hot-reload intentionally captures graph compilation errors and preserves the previous shader state.")]
    public bool UpdateShaderGraph(ShaderGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);

        if (!_assetsByName.TryGetValue(graph.Name, out ShaderAsset? existing))
        {
            return false;
        }

        if (_graphEmitter is null)
        {
            Pipelines.RecordReloadError($"Cannot update shader graph '{graph.Name}' without an active shader graph emitter.");
            return false;
        }

        ShaderGraphCompilation compilation;
        try
        {
            compilation = ShaderGraphCompiler.Compile(graph, _graphEmitter);
        }
        catch (Exception ex)
        {
            Pipelines.RecordReloadError($"[{graph.Name}] {ex.Message}");
            return false;
        }

        string primaryPath = GetGeneratedSurfacePath(graph.Name, wgsl: false);
        string secondaryPath = GetGeneratedSurfacePath(graph.Name, wgsl: true);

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

        _ = Pipelines.InvalidateShader(existing.Id);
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
            return false;
        }

        return true;
    }

    /// <summary>
    /// Returns the logical source path under which the surface generated from a shader graph named <paramref name="graphName"/> is stored.
    /// </summary>
    /// <param name="graphName">The shader graph name.</param>
    /// <param name="wgsl"><see langword="true"/> to return the WGSL path; <see langword="false"/> to return the HLSL path.</param>
    /// <returns>A path of the form <c>Hlsl/Generated/&lt;name&gt;.surface.hlsl</c> or <c>Wgsl/Generated/&lt;name&gt;.surface.wgsl</c>.</returns>
    public static string GetGeneratedSurfacePath(string graphName, bool wgsl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(graphName);
        var sb = new StringBuilder(graphName.Length + 32);
        sb.Append(wgsl ? "Wgsl/Generated/" : "Hlsl/Generated/");
        foreach (char c in graphName)
        {
            sb.Append(char.IsAsciiLetterOrDigit(c) ? c : '_');
        }

        sb.Append(wgsl ? ".surface.wgsl" : ".surface.hlsl");
        return sb.ToString();
    }

    /// <summary>
    /// Registers a surface-based <see cref="ShaderAsset"/> backed by the standard forward, transparent, shadow, and RSM passes.
    /// </summary>
    public ShaderAsset RegisterSurfaceShader(
        string name,
        string surfaceHlslPath,
        string? surfaceWgslPath = null,
        ShadingModelId defaultShadingModel = ShadingModelId.Pbr,
        ShaderFeatureFlags? supportedFeatures = null)
    {
        return RegisterBuiltInSurfaceShader(
            name,
            defaultShadingModel,
            surfaceHlslPath,
            surfaceWgslPath,
            supportedFeatures ?? BuiltInSupportedFeatures);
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
        string surfaceHlslPath,
        string? surfaceWgslPath,
        ShaderFeatureFlags supportedFeatures = default)
    {
        if (supportedFeatures == default)
        {
            supportedFeatures = BuiltInSupportedFeatures;
        }

        if (_assetsByName.TryGetValue(name, out ShaderAsset? existing))
        {
            return existing;
        }

        ushort id = _nextShaderId++;
        var asset = new ShaderAsset(id, name, supportedFeatures, defaultShadingModel, surfaceHlslPath, surfaceWgslPath);
        asset.SetPass(ShaderPassId.ForwardMain, new ShaderPassSource
        {
            HlslPath = "Hlsl/Passes/ForwardMain.hlsl",
            WgslPath = "Wgsl/Passes/ForwardMain.wgsl",
            VertexEntryPoint = "MainVS",
            PixelEntryPoint = "MainPS"
        });
        asset.SetPass(ShaderPassId.Transparent, new ShaderPassSource
        {
            HlslPath = "Hlsl/Passes/Transparent.hlsl",
            WgslPath = "Wgsl/Passes/Transparent.wgsl",
            VertexEntryPoint = "MainVS",
            PixelEntryPoint = "TransparentPS"
        });
        asset.SetPass(ShaderPassId.ShadowCaster, new ShaderPassSource
        {
            HlslPath = "Hlsl/Passes/ShadowCaster.hlsl",
            WgslPath = "Wgsl/Passes/ShadowCaster.wgsl",
            VertexEntryPoint = "ShadowVS",
            PixelEntryPoint = "ShadowAlphaPS"
        });
        asset.SetPass(ShaderPassId.DepthPrePass, new ShaderPassSource
        {
            HlslPath = "Hlsl/Passes/DepthPrePass.hlsl",
            WgslPath = "Wgsl/Passes/DepthPrePass.wgsl",
            VertexEntryPoint = "DepthVS",
            PixelEntryPoint = "DepthPS"
        });
        asset.SetPass(ShaderPassId.RsmCaster, new ShaderPassSource
        {
            HlslPath = "Hlsl/Passes/RsmCaster.hlsl",
            WgslPath = "Wgsl/Passes/RsmCaster.wgsl",
            VertexEntryPoint = "RsmVS",
            PixelEntryPoint = "RsmPS"
        });
        asset.SetPass(ShaderPassId.MeshletForward, new ShaderPassSource
        {
            HlslPath = "Hlsl/Passes/MeshletForward.hlsl",
            WgslPath = string.Empty,
            AmplificationEntryPoint = "MainAS",
            MeshEntryPoint = "MainMS",
            PixelEntryPoint = "MainPS"
        });
        asset.SetPass(ShaderPassId.Outline, new ShaderPassSource
        {
            HlslPath = "Hlsl/Passes/Outline.hlsl",
            WgslPath = "Wgsl/Passes/Outline.wgsl",
            VertexEntryPoint = "OutlineVS",
            PixelEntryPoint = "OutlinePS"
        });

        _assetsById[id] = asset;
        _assetsByName[name] = asset;
        return asset;
    }
}
