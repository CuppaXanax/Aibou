using Aibou.Rhi;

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

    private static readonly ShaderFeatureFlags BuiltInSupportedFeatures =
        ShaderFeatureFlags.Skinned |
        ShaderFeatureFlags.Morph |
        ShaderFeatureFlags.AlphaTest |
        ShaderFeatureFlags.DoubleSided |
        ShaderFeatureFlags.NormalMap |
        ShaderFeatureFlags.Emissive |
        ShaderFeatureFlags.Instanced |
        ShaderFeatureFlags.VertexColor |
        ShaderFeatureFlags.MetalRoughTex;

    private readonly Dictionary<ushort, ShaderAsset> _assetsById = new();
    private readonly Dictionary<string, ShaderAsset> _assetsByName = new(StringComparer.OrdinalIgnoreCase);
    private ushort _nextShaderId = 1;

    /// <summary>
    /// Gets the in-memory source override provider positioned at the top of the resolution chain.
    /// </summary>
    public InMemoryShaderSourceProvider InMemorySources { get; }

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
    /// Initializes a new <see cref="ShaderLibrary"/> and registers the built-in <c>Standard</c>, <c>MToon</c>, and <c>Unlit</c> shader assets.
    /// </summary>
    public ShaderLibrary(IRhiDevice device, IShaderCompiler compiler, IShaderSourceProvider? extraProvider = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(compiler);

        InMemorySources = new InMemoryShaderSourceProvider();
        var embedded = new EmbeddedShaderSourceProvider();
        SourceProvider = extraProvider is not null
            ? new CompositeShaderSourceProvider(InMemorySources, extraProvider, embedded)
            : new CompositeShaderSourceProvider(InMemorySources, embedded);

        Preprocessor = new ShaderPreprocessor(SourceProvider);
        bool isWebGpu = string.Equals(device.BackendName, "WebGPU", StringComparison.OrdinalIgnoreCase);
        VariantCache = new ShaderVariantCache(compiler, Preprocessor, SourceProvider, GetAsset, isWebGpu);
        Pipelines = new PipelineVariantCache(device, VariantCache, GetAsset);

        RegisterBuiltInSurfaceShader(
            StandardTemplateName,
            ShadingModelId.Pbr,
            "Hlsl/Surfaces/Standard.surface.hlsl",
            "Wgsl/Surfaces/Standard.surface.wgsl");

        RegisterBuiltInSurfaceShader(
            MToonTemplateName,
            ShadingModelId.MToon,
            "Hlsl/Surfaces/MToon.surface.hlsl",
            "Wgsl/Surfaces/MToon.surface.wgsl");

        RegisterBuiltInSurfaceShader(
            UnlitTemplateName,
            ShadingModelId.Unlit,
            "Hlsl/Surfaces/Unlit.surface.hlsl",
            "Wgsl/Surfaces/Unlit.surface.wgsl");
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

        _assetsById[id] = asset;
        _assetsByName[name] = asset;
        return asset;
    }
}
