using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Cooking;
using Aibou.Content.Materials;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Shaders.Graph;
using Aibou.RHI.Vulkan;
using Aibou.RHI.WebGpu;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.Shaders.Cooker;

namespace Aibou.Cooker;

internal sealed class ShaderCookConfiguration
{
    [JsonPropertyName("renderer")]
    public ShaderCookRendererOptions Renderer { get; set; } = new();

    [JsonPropertyName("tiers")]
    public ShaderCookTier[]? Tiers { get; set; }

    [JsonPropertyName("qualities")]
    public ShaderCookQuality[]? Qualities { get; set; }

    [JsonPropertyName("sourceOverrides")]
    public Dictionary<string, string>? SourceOverrides { get; set; }

    [JsonPropertyName("extraRequests")]
    public ShaderCookExtraRequest[]? ExtraRequests { get; set; }

    [JsonPropertyName("extraGeneratedShaderEntries")]
    public ShaderCookGeneratedShaderEntry[]? ExtraGeneratedShaderEntries { get; set; }

    [JsonPropertyName("extraPipelineVariants")]
    public ShaderCookExtraPipeline[]? ExtraPipelineVariants { get; set; }

    [JsonPropertyName("extraShaderVariants")]
    public ShaderCookExtraShader[]? ExtraShaderVariants { get; set; }
}

internal sealed class ShaderCookRendererOptions
{
    [JsonConverter(typeof(JsonStringEnumConverter<RenderStrategy>))]
    public RenderStrategy Strategy { get; set; } = RenderStrategy.Hybrid;
    public bool UseDefault3DPasses { get; set; }
    public bool IncludeBuiltInShaders { get; set; } = true;
    public bool EnableComputeSkinCache { get; set; }
    public bool EnableSky { get; set; } = true;
    public int MaxShadowedSpotLights { get; set; } = 4;
    public int MaxShadowedPointLights { get; set; }
    public int MaxShadowedAreaLights { get; set; }
    public int LocalShadowSlotBudget { get; set; } = 16;
    public bool EnableProbeGi { get; set; } = true;
    public bool EnableHairShadow { get; set; }
    public bool EnableDepthPrePass { get; set; }
    public bool EnableSsao { get; set; } = true;
    public bool EnableRayTracedShadows { get; set; }
    public bool EnableRayTracedReflections { get; set; }
    public bool EnableHybridReflections { get; set; }
    public bool HybridReflectionRayQueries { get; set; } = true;
    public bool EnableRayQueries { get; set; }
    public bool EnablePathTracing { get; set; }
    public bool EnableSprites { get; set; }
    public bool EnableVirtualGeometry { get; set; }
    public bool EnableDynamicLighting { get; set; }
    public bool EnableAtmosphere { get; set; }
    public bool EnableSsr { get; set; }
    public bool EnableTaa { get; set; }
    public bool EnableDepthOfField { get; set; }
    public bool EnableMotionBlur { get; set; }
    public bool EnableBloom { get; set; }
    public bool EnableRetroPost { get; set; }
    public bool EnableFxaa { get; set; }
    public bool EnableSmaa { get; set; }
    public bool UseInternalResolution { get; set; }
    public uint MsaaSampleCount { get; set; } = 1;

    public RendererOptions ToRendererOptions()
    {
        bool lowResolution = UseInternalResolution;
        RendererOptions options = new()
        {
            UseDefault3DPasses = UseDefault3DPasses,
            Strategy = Strategy,
            MsaaSampleCount = MsaaSampleCount,
            IncludeBuiltInShaders = IncludeBuiltInShaders,
            EnableComputeSkinCache = EnableComputeSkinCache,
            EnableSky = EnableSky,
            MaxShadowedSpotLights = MaxShadowedSpotLights,
            MaxShadowedPointLights = MaxShadowedPointLights,
            MaxShadowedAreaLights = MaxShadowedAreaLights,
            LocalShadowSlotBudget = LocalShadowSlotBudget,
            EnableProbeGi = EnableProbeGi,
            EnableHairShadow = EnableHairShadow,
            EnableDepthPrePass = EnableDepthPrePass,
            EnableSsao = EnableSsao,
            EnableRayTracedShadows = EnableRayTracedShadows,
            EnableRayTracedReflections = EnableRayTracedReflections,
            EnableHybridReflections = EnableHybridReflections,
            HybridReflectionRayQueries = HybridReflectionRayQueries,
            EnableRayQueries = EnableRayQueries,
            EnablePathTracing = EnablePathTracing,
            EnableDynamicLighting = EnableDynamicLighting,
            EnableAtmosphere = EnableAtmosphere,
            EnableSsr = EnableSsr,
            EnableTaa = EnableTaa,
            EnableDepthOfField = EnableDepthOfField,
            EnableMotionBlur = EnableMotionBlur,
            EnableBloom = EnableBloom,
            EnableRetroPost = EnableRetroPost,
            EnableFxaa = EnableFxaa,
            EnableSmaa = EnableSmaa,
            Width = lowResolution ? 2u : 1u,
            Height = lowResolution ? 2u : 1u,
            InternalWidth = lowResolution ? 1u : 0u,
            InternalHeight = lowResolution ? 1u : 0u
        };
        if (EnableSprites)
        {
            options.AddSprites();
        }
        if (EnableVirtualGeometry)
        {
            options.AddVirtualGeometry();
        }
        if (EnablePathTracing || EnableRayQueries || EnableDynamicLighting || EnableRayTracedShadows ||
            EnableRayTracedReflections || EnableHybridReflections)
        {
            options.AddPathTracing();
        }
        options.Validate();
        return options;
    }
}

internal sealed class ShaderCookQuality
{
    public string Name { get; set; } = string.Empty;
    public string[] Features { get; set; } = [];
}

internal sealed class ShaderCookTier
{
    public string Name { get; set; } = string.Empty;
    public bool MeshShaders { get; set; }
    public bool RayTracing { get; set; }
    public bool ShaderModel66 { get; set; }
}

internal sealed class ShaderCookExtraRequest
{
    public string Name { get; set; } = string.Empty;
    public string LogicalPath { get; set; } = string.Empty;
    public string EntryPoint { get; set; } = string.Empty;
    public string Stage { get; set; } = string.Empty;
    public string[]? Requires { get; set; }
}

internal sealed class ShaderCookGeneratedShaderEntry
{
    public string Module { get; set; } = string.Empty;
    public string EntryPoint { get; set; } = string.Empty;
    public string? RequestName { get; set; }
    public Dictionary<string, string>? Defines { get; set; }
    public string[]? Requires { get; set; }
}

internal sealed class ShaderCookExtraPipeline
{
    public string Material { get; set; } = string.Empty;
    public string Pass { get; set; } = string.Empty;
    public int TargetLayoutId { get; set; }
    public string[]? Requires { get; set; }
}

internal sealed class ShaderCookExtraShader
{
    public string Material { get; set; } = string.Empty;
    public string Pass { get; set; } = string.Empty;
    public string Stage { get; set; } = string.Empty;
    public string[]? Features { get; set; }
    public string? ShadingModel { get; set; }
    public string[]? Requires { get; set; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(ShaderCookConfiguration))]
internal partial class ShaderCookJson : JsonSerializerContext;

internal sealed class ShaderCookConfigurationException(
    string message,
    int line = 0,
    int column = 0,
    Exception? inner = null) : IOException(message, inner)
{
    public int Line { get; } = line;
    public int Column { get; } = column;
}

internal sealed class ShaderArchiveCooker :
    IAssetCooker,
    IAssetCookerAggregateInputs,
    IAssetCookerSyntheticSource,
    IAssetCookerToolIdentity
{
    public const string ConfigurationExtension = ".aiboushaders";
    public const string ArchivePath = "Shaders/shaders.bin";
    private const string DefaultSourcePath = "Aibou.Default.aiboushaders";
    private static readonly IReadOnlyCollection<string> AggregateTypes =
        Array.AsReadOnly(new[] { "material", "shader-source", "shader-graph" });
    private static readonly HashSet<string> SupportedSurfaceTextureSlots = new(StringComparer.OrdinalIgnoreCase)
    {
        MaterialParameterNames.BaseColor,
        MaterialParameterNames.Normal,
        MaterialParameterNames.MetalRough,
        MaterialParameterNames.Emissive,
        MaterialParameterNames.Ramp,
        MaterialParameterNames.Ilm,
        MaterialParameterNames.SdfFace,
        MaterialParameterNames.Custom0
    };
    private static readonly byte[] DefaultSource = "{}"u8.ToArray();

    // The cooker's own engine code decides which variants exist and how their source is written.
    private static readonly Lazy<string> CookerIdentity = new(static () =>
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string path in Directory.EnumerateFiles(AppContext.BaseDirectory, "Aibou.*.dll").Order(StringComparer.Ordinal))
        {
            hash.AppendData(SHA256.HashData(File.ReadAllBytes(path)));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    });

    private readonly string? _dxcPath;
    private readonly GameShaderManifest _gameShaders;
    private readonly string[]? _graphicsBackends;
    private readonly Func<string, IShaderCompiler>? _compilerFactory;
    private readonly string? _nagaExecutable;
    private readonly CookJobs _jobs;

    public string Name => nameof(ShaderArchiveCooker);
    public string AssetType => "shader-archive";
    public int Version => 15;
    public IReadOnlyCollection<string> AggregateAssetTypes => AggregateTypes;
    public string SyntheticSourcePath => DefaultSourcePath;
    public ReadOnlyMemory<byte> SyntheticSourceBytes => DefaultSource;

    public ShaderArchiveCooker(
        string? dxcPath,
        IEnumerable<string>? shaderAssemblies = null,
        IEnumerable<string>? graphicsBackends = null,
        Func<string, IShaderCompiler>? compilerFactory = null,
        string? nagaExecutable = null,
        CookJobs? jobs = null)
    {
        _dxcPath = string.IsNullOrWhiteSpace(dxcPath) ? null : Path.GetFullPath(dxcPath);
        _gameShaders = new GameShaderManifest(shaderAssemblies ?? []);
        _graphicsBackends = NormalizeGraphicsBackends(graphicsBackends);
        _compilerFactory = compilerFactory;
        _nagaExecutable = nagaExecutable;
        _jobs = jobs ?? CookJobs.Serial;
    }

    public bool CanCook(string sourcePath) =>
        sourcePath.EndsWith(ConfigurationExtension, StringComparison.OrdinalIgnoreCase);

    public string GetCookedRelativePath(string sourceRelativePath) => ArchivePath;

    public IReadOnlyList<AssetCookDependency> GetDependencies(ReadOnlySpan<byte> sourceBytes)
    {
        ShaderCookConfiguration configuration = ParseConfiguration(sourceBytes);
        List<AssetCookDependency> dependencies = [];
        if (configuration.SourceOverrides is not null)
        {
            foreach (string path in configuration.SourceOverrides.Values)
            {
                (int line, int column) = FindJsonValueLocation(sourceBytes, path);
                dependencies.Add(new AssetCookDependency(path, "shader-source", line, column));
            }
        }

        return dependencies
            .OrderBy(static dependency => dependency.Path, StringComparer.Ordinal)
            .ToArray();
    }

    public async ValueTask<AssetCookResult> CookAsync(
        AssetCookContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await CookCoreAsync(context, cancellationToken).ConfigureAwait(false);
        }
        catch (ShaderCookConfigurationException)
        {
            throw;
        }
        catch (WgslValidatorUnavailableException exception)
        {
            throw new InvalidOperationException(exception.Message, exception.InnerException);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new ShaderCookConfigurationException(exception.Message, 1, 1, exception);
        }
    }

    private async ValueTask<AssetCookResult> CookCoreAsync(
        AssetCookContext context,
        CancellationToken cancellationToken)
    {
        byte[] sourceBytes = context.SourceRelativePath == SyntheticSourcePath
            ? SyntheticSourceBytes.ToArray()
            : await File.ReadAllBytesAsync(context.SourcePath, cancellationToken).ConfigureAwait(false);
        ShaderCookConfiguration configuration = ParseConfiguration(sourceBytes);
        List<(string Path, MaterialAssetDto Dto)> materialDtos = [];
        foreach (AssetCookAggregateInput input in context.AggregateInputs
                     .Where(static input => input.AssetType == "material")
                     .OrderBy(static input => input.SourceRelativePath, StringComparer.Ordinal))
        {
            MaterialAssetDto dto = JsonSerializer.Deserialize(input.SourceBytes.Span, MaterialJsonContext.Default.MaterialAssetDto)
                ?? throw new InvalidDataException($"Material '{input.SourceRelativePath}' is empty.");
            materialDtos.Add((input.SourceRelativePath, dto));
        }

        string target = context.TargetPlatform;
        bool isWeb = target == "web";
        IShaderGraphEmitter emitter = target switch
        {
            "windows" when OperatingSystem.IsWindowsVersionAtLeast(10) => new HlslGraphEmitter(),
            "windows" => throw new PlatformNotSupportedException("Windows shader graphs must be cooked on Windows 10 or later."),
            "linux" => new VulkanHlslGraphEmitter(),
            "web" => new WgslGraphEmitter(),
            _ => throw new InvalidDataException($"Unsupported shader cook target '{target}'.")
        };
        RHIShaderTarget shaderTarget = isWeb ? RHIShaderTarget.Wgsl : RHIShaderTarget.Hlsl6_6;
        string[] formats = ResolveGraphicsBackends(target);
        BuiltInMaterialShaderCatalog catalog = BuiltInMaterialShaderCatalog.Create(emitter);
        List<ShaderGraphAsset> graphAssets = context.AggregateInputs
            .Where(static input => input.AssetType == "shader-graph")
            .OrderBy(static input => input.SourceRelativePath, StringComparer.Ordinal)
            .Select(input => ShaderGraphAssetCodec.Deserialize(Encoding.UTF8.GetString(input.SourceBytes.Span)))
            .ToList();
        foreach (ShaderGraphAsset graph in graphAssets)
        {
            catalog.RegisterGraph(graph, ShaderGraphCooker.Compile(graph, emitter));
        }

        foreach (ShaderContract contract in _gameShaders.Contracts.Values.OrderBy(static contract => contract.AssetId, StringComparer.Ordinal))
        {
            foreach (ShaderSurfaceDescriptor descriptor in contract.Surfaces)
            {
                if (descriptor.Family == ShaderSurfaceFamily.None)
                {
                    continue;
                }

                ShaderSurfaceReference surface = new(Guid.Parse(contract.AssetId), Guid.Parse(descriptor.AssetId));
                if (!_gameShaders.TryResolveSurface(surface, out _, out _, out GeneratedShaderModule? module) || module is null)
                {
                    throw new InvalidDataException(
                        $"Shader surface '{descriptor.Name}' ({descriptor.AssetId}) has no resolvable generated module.");
                }

                ShaderAsset shader = catalog.RegisterSurface(surface, module);
            }
        }

        HashSet<string> customTemplateNames = new(catalog.Shaders.Select(static shader => shader.Name), StringComparer.OrdinalIgnoreCase);
        customTemplateNames.UnionWith(graphAssets.Select(static graph => graph.AssetId));
        foreach ((string path, MaterialAssetDto dto) in materialDtos)
        {
            try
            {
                MaterialAssetValidator.Validate(dto, customTemplateNames);
            }
            catch (InvalidDataException exception)
            {
                throw new InvalidDataException($"Material '{path}' is invalid: {exception.Message}", exception);
            }
        }

        IShaderSourceProvider sources = CreateSourceProvider(context, configuration, catalog, shaderTarget);
        List<ShaderSetMaterial> shaderMaterialList = [];
        Dictionary<string, ShaderAsset> shaderByTemplate = catalog.Shaders
            .ToDictionary(static shader => shader.Name, StringComparer.OrdinalIgnoreCase);
        Dictionary<string, ShaderAsset> shaderByGraphId = new(StringComparer.Ordinal);
        foreach (ShaderGraphAsset graph in graphAssets)
        {
            if (catalog.TryResolveGraph(graph.AssetId, out ShaderAsset? graphShader) && graphShader is not null)
            {
                shaderByGraphId[graph.AssetId] = graphShader;
            }
        }
        foreach ((string path, MaterialAssetDto dto) in materialDtos)
        {
            AibouMaterial material = MaterialAssetValidator.ToMaterial(dto, Path.GetFileNameWithoutExtension(path));
            ShaderAsset shader;
            if (dto.Surface is { } surfaceDto)
            {
                ShaderSurfaceReference surface = new(Guid.Parse(surfaceDto.ContractId), Guid.Parse(surfaceDto.SurfaceId));
                if (!catalog.TryResolveSurface(surface, out ShaderAsset? surfaceShader) || surfaceShader is null)
                {
                    throw new InvalidDataException(
                        $"Material '{path}' references unknown shader surface '{surface.ContractAssetId:D}/{surface.SurfaceId:D}'.");
                }

                if (!_gameShaders.TryResolveSurface(
                        surface,
                        out _,
                        out ShaderSurfaceDescriptor? surfaceDescriptor,
                        out _) ||
                    surfaceDescriptor is null)
                {
                    throw new InvalidDataException(
                        $"Material '{path}' references shader surface '{surface.ContractAssetId:D}/{surface.SurfaceId:D}' that is not present in the referenced shader libraries.");
                }
                ValidateSurfaceMaterial(path, dto, surfaceDescriptor);
                shader = surfaceShader;
            }
            else if (!shaderByGraphId.TryGetValue(dto.Template ?? string.Empty, out shader!) &&
                     !shaderByTemplate.TryGetValue(dto.Template ?? string.Empty, out shader!))
            {
                throw new InvalidDataException($"Material '{path}' uses unsupported shader template or graph ID '{dto.Template}'.");
            }

            MaterialShaderMapping mapping = MaterialShaderMapping.FromTemplate(
                material,
                new MaterialTemplate(shader.Name, shader, shader.DefaultShadingModel));
            ShaderFeatureFlags declaredFeatures = MaterialShaderMapping.GetDeclaredTextureFeatures(dto);
            shaderMaterialList.Add(new ShaderSetMaterial(
                path,
                shader,
                mapping.Features | declaredFeatures,
                mapping.ShadingModel,
                mapping.State));
            foreach ((string profile, ShaderAsset profileShader) in EnumerateProfileTargets(catalog.Shaders))
            {
                MaterialShaderMapping profileMapping = MaterialShaderMapping.FromTemplate(
                    material,
                    new MaterialTemplate(profileShader.Name, profileShader, profileShader.DefaultShadingModel));
                shaderMaterialList.Add(new ShaderSetMaterial(
                    $"profile:{path}:{profile}",
                    profileShader,
                    profileMapping.Features | declaredFeatures,
                    profileMapping.ShadingModel,
                    profileMapping.State));
            }
        }
        shaderMaterialList.AddRange(catalog.Shaders.Select(shader =>
        {
            AibouMaterial material = new() { ShaderTemplate = shader.Name };
            MaterialShaderMapping mapping = MaterialShaderMapping.FromTemplate(
                material,
                new MaterialTemplate(shader.Name, shader, shader.DefaultShadingModel));
            return new ShaderSetMaterial(
                $"catalog:{shader.Name}",
                shader,
                mapping.Features,
                mapping.ShadingModel,
                mapping.State);
        }));
        ShaderSetMaterial[] shaderMaterials = shaderMaterialList.ToArray();
        IReadOnlyList<ShaderAsset> shaders = catalog.Shaders;

        RendererOptions options = configuration.Renderer.ToRendererOptions();
        ShaderCookTier[] tierDeclarations = configuration.Tiers ?? DefaultTiers(isWeb);
        ValidateTierCoverage(tierDeclarations, isWeb, sourceBytes);
        RendererShaderTier[] tiers = tierDeclarations
            .Select(static tier => new RendererShaderTier(tier.Name, tier.MeshShaders, tier.RayTracing, tier.ShaderModel66))
            .ToArray();
        ShaderSetExtraRequest[] extras = CreateExtraRequests(
            sources,
            configuration,
            tiers,
            shaderTarget);
        ShaderSetExtraGeneratedShaderEntry[] generatedEntries = CreateExtraGeneratedShaderEntries(
            configuration,
            sourceBytes);
        Dictionary<string, ShaderSetMaterial> materialMap = shaderMaterials
            .ToDictionary(static material => material.Name, StringComparer.OrdinalIgnoreCase);
        ShaderSetExtraPipelineVariant[] extraPipelines = (configuration.ExtraPipelineVariants ?? [])
            .Select(extra =>
            {
                ShaderSetMaterial material = FindMaterial(extra.Material, materialMap);
                ShaderPassId pass = Enum.Parse<ShaderPassId>(extra.Pass, ignoreCase: true);
                ShaderPermutationKey permutation = ShaderPermutationKey.Normalize(
                    material.Features,
                    material.ShadingModel,
                    material.Shader.SupportedFeatures,
                    pass);
                return new ShaderSetExtraPipelineVariant(
                    new PipelineVariantKey(
                        material.Shader.Id,
                        pass,
                        (byte)extra.TargetLayoutId,
                        material.State,
                        permutation),
                    ParseCapabilities(extra.Requires));
            })
            .ToArray();
        ShaderSetExtraShaderVariant[] extraShaders = (configuration.ExtraShaderVariants ?? [])
            .Select(extra =>
            {
                ShaderSetMaterial material = FindMaterial(extra.Material, materialMap);
                ShaderPassId pass = Enum.Parse<ShaderPassId>(extra.Pass, ignoreCase: true);
                ShaderFeatureFlags features = extra.Features is null
                    ? material.Features
                    : ParseFeatures(extra.Features);
                ShadingModelId shadingModel = extra.ShadingModel is null
                    ? material.ShadingModel
                    : Enum.Parse<ShadingModelId>(extra.ShadingModel, ignoreCase: true);
                ShaderPermutationKey permutation = ShaderPermutationKey.Normalize(
                    features,
                    shadingModel,
                    material.Shader.SupportedFeatures,
                    pass);
                return new ShaderSetExtraShaderVariant(
                    new ShaderVariantKey(
                        material.Shader.Id,
                        pass,
                        Enum.Parse<ShaderStage>(extra.Stage, ignoreCase: true),
                        permutation),
                    ParseCapabilities(extra.Requires));
            })
            .ToArray();
        ShaderSet set = ShaderSet.ForRenderer(
            shaders,
            shaderMaterials,
            options,
            tiers,
            shaderTarget,
            sourceOverrides: sources,
            sourceFallback: sources,
            graphEmitter: emitter,
            extraPipelines: extraPipelines,
            extraShaderVariants: extraShaders,
            extraRequests: extras,
            extraGeneratedShaderEntries: generatedEntries,
            qualities: configuration.Qualities?.Select(static quality =>
                new ShaderSetQuality(quality.Name, ParseFeatures(quality.Features))));

        string configurationPath = context.SourceRelativePath == SyntheticSourcePath
            ? "Shaders.aiboushaders"
            : context.SourceRelativePath;
        ShaderVariantArchiveMetadata archiveMetadata = new(
            configurationPath,
            RendererShaderConfiguration.GetCookRelevantOptions(options),
            tiers.Select(static tier => new ShaderVariantCapabilityTier(
                tier.Name,
                tier.MeshShaders,
                tier.RayTracing,
                tier.ShaderModel66)));
        SortedDictionary<string, byte[]> archives = new(StringComparer.Ordinal);
        foreach (string format in formats)
        {
            IShaderCompiler compiler = CreateCompiler(format);
            byte[] backendArchive;
            try
            {
                backendArchive = ParallelShaderSetCooker.Cook(
                    set,
                    format,
                    shaderTarget,
                    sources,
                    compiler,
                    archiveMetadata,
                    _jobs);
            }
            finally
            {
                (compiler as WgslSemanticShaderCompiler)?.SavePassed();
            }

            if (backendArchive.Length == 0)
            {
                throw new InvalidDataException($"Cooking the required {format} shader archive produced no output.");
            }

            _ = ShaderVariantArchive.Open(format, backendArchive);
            archives.Add(format, backendArchive);
        }

        byte[] archive = archives.Count == 1
            ? archives.Single().Value
            : ShaderVariantArchive.Bundle(archives);
        if (archive.Length == 0)
        {
            throw new InvalidDataException("Bundling the required graphics backend shader archives produced no output.");
        }
        await File.WriteAllBytesAsync(context.OutputPath, archive, cancellationToken).ConfigureAwait(false);
        return new AssetCookResult(context.SourceRelativePath, context.OutputRelativePath, sourceBytes.LongLength, archive.LongLength, false, Name);
    }

    private static IEnumerable<(string Profile, ShaderAsset Shader)> EnumerateProfileTargets(
        IReadOnlyList<ShaderAsset> shaders)
    {
        ShaderAsset standard = shaders.Single(static shader =>
            string.Equals(shader.Name, ShaderLibrary.StandardTemplateName, StringComparison.OrdinalIgnoreCase));
        ShaderAsset mtoon = shaders.Single(static shader =>
            string.Equals(shader.Name, ShaderLibrary.MToonTemplateName, StringComparison.OrdinalIgnoreCase));
        yield return ("Pbr", standard);
        yield return ("MToonUnlit", mtoon);
        yield return ("MToonLit", mtoon);
        yield return ("ToonSubsurface", mtoon);
        yield return ("ToonSubsurfaceProfile", mtoon);
        foreach (ShaderAsset shader in shaders)
        {
            yield return ($"Custom:{shader.Name}", shader);
        }
    }

    internal static void ValidateSurfaceMaterial(
        string materialPath,
        MaterialAssetDto material,
        ShaderSurfaceDescriptor surface)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(materialPath);
        ArgumentNullException.ThrowIfNull(material);
        ArgumentNullException.ThrowIfNull(surface);

        MaterialAssetSurfaceDto reference = material.Surface
            ?? throw new InvalidDataException($"Material '{materialPath}' does not specify a shader surface.");
        if (reference.LayoutVersion != surface.LayoutVersion)
        {
            throw new InvalidDataException(
                $"Material '{materialPath}' is incompatible with shader surface '{surface.Name}': " +
                $"surface.layoutVersion is {reference.LayoutVersion}, but the referenced library requires {surface.LayoutVersion}. " +
                "Update the material layout version or use a matching shader library, then recook and republish.");
        }

        Dictionary<string, ShaderSurfaceParameterDescriptor> parameters =
            surface.Parameters.ToDictionary(static parameter => parameter.Name, StringComparer.OrdinalIgnoreCase);
        if (material.Scalars is not null)
        {
            ValidateScalarParameters("scalars", material.Scalars);
        }
        if (material.Custom is not null)
        {
            ValidateScalarParameters("custom", material.Custom);
        }
        if (material.Vectors is not null)
        {
            foreach ((string name, float[] values) in material.Vectors)
            {
                if (!parameters.TryGetValue(name, out ShaderSurfaceParameterDescriptor? parameter))
                {
                    continue;
                }
                if (!parameter.IsVector)
                {
                    throw new InvalidDataException(
                        $"Material '{materialPath}' field 'vectors.{name}' is a vector, but shader surface '{surface.Name}' declares it as a scalar in row {parameter.Row}.");
                }
                if (values is not { Length: 4 } || values.Any(static value => !float.IsFinite(value)))
                {
                    throw new InvalidDataException(
                        $"Material '{materialPath}' field 'vectors.{name}' must contain four finite values for shader surface '{surface.Name}'.");
                }
            }
        }

        if (material.Textures is not null)
        {
            foreach ((string name, string value) in material.Textures)
            {
                bool isCustom0 = string.Equals(name, MaterialParameterNames.Custom0, StringComparison.OrdinalIgnoreCase);
                if (!string.IsNullOrWhiteSpace(value) &&
                    (!SupportedSurfaceTextureSlots.Contains(name) || (isCustom0 && !surface.UsesCustom0Texture)))
                {
                    string supportedResources = string.Join(
                        ", ",
                        SupportedSurfaceTextureSlots
                            .Where(slot => !string.Equals(slot, MaterialParameterNames.Custom0, StringComparison.OrdinalIgnoreCase) ||
                                surface.UsesCustom0Texture)
                            .Order(StringComparer.OrdinalIgnoreCase));
                    throw new InvalidDataException(
                        $"Material '{materialPath}' binds unsupported texture resource '{name}' to shader surface '{surface.Name}'. " +
                        $"Supported renderer resources are: {supportedResources}.");
                }
            }
        }

        void ValidateScalarParameters(string field, Dictionary<string, float> values)
        {
            foreach ((string name, float value) in values)
            {
                if (!parameters.TryGetValue(name, out ShaderSurfaceParameterDescriptor? parameter))
                {
                    continue;
                }
                if (parameter.IsVector)
                {
                    throw new InvalidDataException(
                        $"Material '{materialPath}' field '{field}.{name}' is a scalar, but shader surface '{surface.Name}' declares it as a vector in row {parameter.Row}.");
                }
                if (!float.IsFinite(value))
                {
                    throw new InvalidDataException(
                        $"Material '{materialPath}' field '{field}.{name}' must be finite for shader surface '{surface.Name}'.");
                }
            }
        }
    }

    public string GetToolIdentity()
    {
        string backends = _graphicsBackends is null
            ? "platform-default"
            : string.Join(';', _graphicsBackends);
        string nagaIdentity = new WgslSemanticShaderCompiler(_nagaExecutable).GetToolIdentity();
        string uiFingerprint = string.Join(":", UiOverlayShaders.UiOverlay.Artifacts.Select(static a => a.Fingerprint));
        string inputs = $"{backends}:{nagaIdentity}:{BuiltInShaders.DependencyFingerprint}:{uiFingerprint}:{CookerIdentity.Value}:{_gameShaders.Identity}";
        if (_dxcPath is null || !File.Exists(_dxcPath))
        {
            return $"missing:{inputs}";
        }
        using FileStream stream = File.OpenRead(_dxcPath);
        return $"{Convert.ToHexString(SHA256.HashData(stream))}:{inputs}";
    }

    private string[] ResolveGraphicsBackends(string target)
    {
        string[] formats = _graphicsBackends ?? target switch
        {
            "windows" => ["dxil"],
            "linux" => ["spirv"],
            "web" => ["wgsl"],
            _ => throw new InvalidDataException($"Unsupported shader cook target '{target}'.")
        };
        string[] allowed = target switch
        {
            "windows" => ["dxil", "spirv"],
            "linux" => ["spirv"],
            "web" => ["wgsl"],
            _ => throw new InvalidDataException($"Unsupported shader cook target '{target}'.")
        };
        string[] unsupported = formats.Except(allowed, StringComparer.Ordinal).ToArray();
        if (unsupported.Length != 0)
        {
            throw new ShaderCookConfigurationException(
                $"Graphics backend(s) {string.Join(", ", unsupported.Select(FormatToBackendName))} are not supported for the '{target}' cook target. " +
                $"Supported backend(s): {string.Join("; ", allowed.Select(FormatToBackendName))}.",
                1,
                1);
        }

        return formats;
    }

    private static string[]? NormalizeGraphicsBackends(IEnumerable<string>? graphicsBackends)
    {
        if (graphicsBackends is null)
        {
            return null;
        }

        List<string> formats = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string? backend in graphicsBackends)
        {
            string value = backend?.Trim() ?? string.Empty;
            string format = value.ToUpperInvariant() switch
            {
                "D3D12" => "dxil",
                "VULKAN" => "spirv",
                "WEBGPU" => "wgsl",
                _ => throw new ArgumentException(
                    $"Unknown graphics backend '{value}'. Use D3D12, Vulkan, or WebGPU.",
                    nameof(graphicsBackends))
            };
            if (!seen.Add(format))
            {
                throw new ArgumentException(
                    $"Graphics backend '{FormatToBackendName(format)}' is declared more than once.",
                    nameof(graphicsBackends));
            }

            formats.Add(format);
        }

        if (formats.Count == 0)
        {
            throw new ArgumentException("At least one graphics backend must be declared.", nameof(graphicsBackends));
        }

        return formats.Order(StringComparer.Ordinal).ToArray();
    }

    private static string FormatToBackendName(string format) => format switch
    {
        "dxil" => "D3D12",
        "spirv" => "Vulkan",
        "wgsl" => "WebGPU",
        _ => format
    };

    internal static ShaderCookConfiguration ParseConfiguration(ReadOnlySpan<byte> source)
    {
        ShaderCookConfiguration configuration;
        try
        {
            configuration = JsonSerializer.Deserialize(source, ShaderCookJson.Default.ShaderCookConfiguration)
                ?? throw new ShaderCookConfigurationException("Shader configuration is empty.", 1, 1);
        }
        catch (JsonException exception)
        {
            throw new ShaderCookConfigurationException(
                exception.Message,
                (int)exception.LineNumber.GetValueOrDefault(-1) + 1,
                (int)exception.BytePositionInLine.GetValueOrDefault(-1) + 1,
                exception);
        }

        if (configuration.Renderer is null)
        {
            throw CreateConfigError("renderer", "The 'renderer' object cannot be null.", source);
        }
        if (configuration.Tiers is { Length: 0 })
        {
            throw CreateConfigError("tiers", "At least one renderer capability tier is required.", source);
        }
        if (configuration.Tiers is not null)
        {
            HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
            foreach (ShaderCookTier tier in configuration.Tiers)
            {
                if (string.IsNullOrWhiteSpace(tier.Name) || !names.Add(tier.Name))
                {
                    throw CreateConfigError("tiers", "Renderer capability tier names must be non-empty and unique.", source);
                }
            }
        }
        if (configuration.Qualities is { } qualities)
        {
            HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
            foreach (ShaderCookQuality quality in qualities)
            {
                if (quality is null || string.IsNullOrWhiteSpace(quality.Name) || !names.Add(quality.Name) ||
                    quality.Features is null || quality.Features.Any(static value =>
                        !Enum.TryParse(value, ignoreCase: true, out ShaderFeatureFlags feature) || !Enum.IsDefined(feature)))
                {
                    throw CreateConfigError("qualities", "Quality choices need unique names and valid shader features.", source);
                }
            }
            if (!qualities.Any(static quality => ParseFeatures(quality.Features) == ShaderFeatureFlags.None))
            {
                throw CreateConfigError("qualities", "Include a base quality with no extra features for default draws.", source);
            }
        }
        if (configuration.SourceOverrides is not null &&
            configuration.SourceOverrides.Any(static pair =>
                string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value)))
        {
            throw CreateConfigError("sourceOverrides", "Shader source override keys and file paths must be non-empty.", source);
        }
        foreach (ShaderCookExtraRequest extra in configuration.ExtraRequests ?? [])
        {
            if (string.IsNullOrWhiteSpace(extra.Name) ||
                string.IsNullOrWhiteSpace(extra.EntryPoint) ||
                !Enum.TryParse(extra.Stage, ignoreCase: true, out ShaderStage stage) ||
                !Enum.IsDefined(stage) ||
                string.IsNullOrWhiteSpace(extra.LogicalPath))
            {
                throw CreateConfigError("extraRequests", "Each extra request needs a name, entryPoint, valid stage, and logicalPath.", source);
            }
            ValidateRequiredCapabilities(extra.Requires, "extraRequests", source);
        }
        foreach (ShaderCookGeneratedShaderEntry extra in configuration.ExtraGeneratedShaderEntries ?? [])
        {
            if (string.IsNullOrWhiteSpace(extra.Module) ||
                string.IsNullOrWhiteSpace(extra.EntryPoint) ||
                (extra.RequestName is not null && string.IsNullOrWhiteSpace(extra.RequestName)) ||
                (extra.Defines is not null && extra.Defines.Any(static pair =>
                    string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null)))
            {
                throw CreateConfigError(
                    "extraGeneratedShaderEntries",
                    "Each generated shader entry needs a module and entryPoint, with non-empty optional requestName/define names.",
                    source);
            }
            ValidateRequiredCapabilities(extra.Requires, "extraGeneratedShaderEntries", source);
        }
        foreach (ShaderCookExtraPipeline extra in configuration.ExtraPipelineVariants ?? [])
        {
            if (string.IsNullOrWhiteSpace(extra.Material) ||
                !Enum.TryParse(extra.Pass, ignoreCase: true, out ShaderPassId pass) ||
                !Enum.IsDefined(pass) ||
                pass == ShaderPassId.Count ||
                extra.TargetLayoutId is < byte.MinValue or > byte.MaxValue)
            {
                throw CreateConfigError("extraPipelineVariants", "Each extra pipeline needs a material, valid pass, and byte-sized targetLayoutId.", source);
            }
            ValidateRequiredCapabilities(extra.Requires, "extraPipelineVariants", source);
        }
        foreach (ShaderCookExtraShader extra in configuration.ExtraShaderVariants ?? [])
        {
            if (string.IsNullOrWhiteSpace(extra.Material) ||
                !Enum.TryParse(extra.Pass, ignoreCase: true, out ShaderPassId pass) ||
                !Enum.IsDefined(pass) ||
                pass == ShaderPassId.Count ||
                !Enum.TryParse(extra.Stage, ignoreCase: true, out ShaderStage stage) ||
                !Enum.IsDefined(stage) ||
                (extra.Features is not null && extra.Features.Any(static value =>
                    !Enum.TryParse(value, ignoreCase: true, out ShaderFeatureFlags feature) ||
                    !Enum.IsDefined(feature))) ||
                (extra.ShadingModel is not null && !Enum.TryParse(extra.ShadingModel, ignoreCase: true, out ShadingModelId _)))
            {
                throw CreateConfigError("extraShaderVariants", "Each extra shader variant needs a material, valid pass/stage, and valid optional permutation fields.", source);
            }
            ValidateRequiredCapabilities(extra.Requires, "extraShaderVariants", source);
        }
        return configuration;
    }

    private static void ValidateRequiredCapabilities(
        string[]? values,
        string property,
        ReadOnlySpan<byte> source)
    {
        if (values is not null && values.Any(static value =>
                !Enum.TryParse(value, ignoreCase: true, out ShaderCapabilityFlags capability) ||
                capability == ShaderCapabilityFlags.None ||
                !Enum.IsDefined(capability)))
        {
            throw CreateConfigError(property, "Requirements must be MeshShaders, RayTracing, or ShaderModel66.", source);
        }
    }

    private static ShaderCookConfigurationException CreateConfigError(string property, string message, ReadOnlySpan<byte> source)
    {
        (int line, int column) = FindJsonPropertyLocation(source, property);
        return new ShaderCookConfigurationException(message, line, column);
    }

    private static (int Line, int Column) FindJsonPropertyLocation(ReadOnlySpan<byte> source, string property)
    {
        Utf8JsonReader reader = new(source);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.PropertyName &&
                string.Equals(reader.GetString(), property, StringComparison.OrdinalIgnoreCase))
            {
                int line = 1;
                int column = 1;
                foreach (byte value in source[..(int)reader.TokenStartIndex])
                {
                    if (value == (byte)'\n')
                    {
                        line++;
                        column = 1;
                    }
                    else
                    {
                        column++;
                    }
                }
                return (line, column);
            }
        }
        return (1, 1);
    }

    private static (int Line, int Column) FindJsonValueLocation(ReadOnlySpan<byte> source, string value)
    {
        Utf8JsonReader reader = new(source);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.String &&
                string.Equals(reader.GetString(), value, StringComparison.Ordinal))
            {
                int line = 1;
                int column = 1;
                foreach (byte character in source[..(int)reader.TokenStartIndex])
                {
                    if (character == (byte)'\n')
                    {
                        line++;
                        column = 1;
                    }
                    else
                    {
                        column++;
                    }
                }
                return (line, column);
            }
        }
        return (1, 1);
    }

    private static void ValidateTierCoverage(ShaderCookTier[] tiers, bool isWeb, ReadOnlySpan<byte> source)
    {
        if (isWeb)
        {
            if (tiers.Any(static tier => tier.MeshShaders || tier.RayTracing))
            {
                throw CreateConfigError("tiers", "WebGPU capability tiers cannot enable mesh shaders or ray tracing.", source);
            }
            return;
        }

        for (int mesh = 0; mesh <= 1; mesh++)
        {
            for (int ray = 0; ray <= 1; ray++)
            {
                for (int model66 = 0; model66 <= 1; model66++)
                {
                    if (!tiers.Any(tier =>
                            tier.MeshShaders == (mesh != 0) &&
                            tier.RayTracing == (ray != 0) &&
                            tier.ShaderModel66 == (model66 != 0)))
                    {
                        throw CreateConfigError(
                            "tiers",
                            $"Renderer tiers must include every hardware capability combination; missing meshShaders={mesh != 0}, rayTracing={ray != 0}, shaderModel66={model66 != 0}. Omit 'tiers' to use the complete defaults.",
                            source);
                    }
                }
            }
        }
    }

    private static ShaderCookTier[] DefaultTiers(bool isWeb)
    {
        if (isWeb)
        {
            return [new ShaderCookTier { Name = "webgpu" }];
        }
        return
        [
            new() { Name = "baseline" },
            new() { Name = "sm66" , ShaderModel66 = true },
            new() { Name = "mesh-sm65", MeshShaders = true },
            new() { Name = "mesh-sm66", MeshShaders = true, ShaderModel66 = true },
            new() { Name = "ray-sm65", RayTracing = true },
            new() { Name = "ray-sm66", RayTracing = true, ShaderModel66 = true },
            new() { Name = "mesh-ray-sm65", MeshShaders = true, RayTracing = true },
            new() { Name = "mesh-ray-sm66", MeshShaders = true, RayTracing = true, ShaderModel66 = true }
        ];
    }

    private IShaderSourceProvider CreateSourceProvider(
        AssetCookContext context,
        ShaderCookConfiguration configuration,
        BuiltInMaterialShaderCatalog catalog,
        RHIShaderTarget target)
    {
        InMemoryShaderSourceProvider sourceOverrides = new();
        if (configuration.SourceOverrides is not null)
        {
            foreach ((string logicalPath, string relativePath) in configuration.SourceOverrides.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
            {
                sourceOverrides.SetSource(logicalPath, ReadSourceDependency(context, relativePath));
            }
        }

        InMemoryShaderSourceProvider generatedGameModules = new();
        ShaderLanguage language = target.IsWgsl ? ShaderLanguage.Wgsl : ShaderLanguage.Hlsl;
        foreach (GeneratedShaderModule module in _gameShaders.Modules.Values)
        {
            if (module.Contract is not { } contract ||
                module.GetArtifact(language) is not { } artifact)
            {
                continue;
            }

            IEnumerable<string> logicalPaths = contract.Surfaces
                .SelectMany(static surface => surface.Passes)
                .Select(static pass => pass.LogicalPath)
                .Append(contract.LogicalPath)
                .Where(static path => !string.IsNullOrWhiteSpace(path))
                .Select(static path => path!)
                .Distinct(StringComparer.Ordinal);
            foreach (string logicalPath in logicalPaths)
            {
                string path = new ShaderPassSource { LogicalPath = logicalPath }.ResolvePath(target);
                if (generatedGameModules.TryReadSource(path, out string previous) &&
                    !string.Equals(previous, artifact.Source, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"Generated shader modules declare different sources at logical path '{logicalPath}'.");
                }

                generatedGameModules.SetSource(path, artifact.Source);
            }
        }

        InMemoryShaderSourceProvider uiSources = new();
        if (UiOverlayShaders.UiOverlay.GetArtifact(language) is { } ui)
        {
            string path = new ShaderPassSource { LogicalPath = UiOverlayShaders.UiOverlayLogicalPath }.ResolvePath(target);
            uiSources.SetSource(path, ui.Source);
        }
        return new CompositeShaderSourceProvider(sourceOverrides, generatedGameModules, uiSources, catalog.SourceProvider);
    }

    private ShaderSetExtraRequest[] CreateExtraRequests(
        IShaderSourceProvider sources,
        ShaderCookConfiguration configuration,
        RendererShaderTier[] tiers,
        RHIShaderTarget target)
    {
        List<ShaderSetExtraRequest> requests = [];
        // Every standalone game entry is mandatory. Do not let optional renderer tier filters
        // silently discard a request that the packaged game can make.
        foreach (GeneratedShaderModule module in _gameShaders.Modules.Values)
        {
            foreach (GeneratedShaderEntry entry in module.Entries)
            {
                try
                {
                    ShaderContract contract = module.Contract ??
                        throw new InvalidOperationException($"Generated shader module '{module.Name}' has no typed contract.");
                    var reference = new ShaderEntryReference(
                        Guid.Parse(contract.AssetId), Guid.Parse(entry.AssetId), entry.Stage);
                    requests.Add(new ShaderSetExtraRequest(module.CreateShaderCompileRequest(target, reference)));
                }
                catch (NotSupportedException exception)
                {
                    throw new InvalidDataException($"Cannot package shader '{module.Name}.{entry.Name}' for {target.Profile}: {exception.Message}", exception);
                }
            }
        }
        foreach (ShaderCookExtraRequest extra in configuration.ExtraRequests ?? [])
        {
            ShaderStage stage = Enum.Parse<ShaderStage>(extra.Stage, ignoreCase: true);
            ShaderCapabilityFlags required = ParseCapabilities(extra.Requires);
            if (stage is ShaderStage.Mesh or ShaderStage.Amplification)
            {
                required |= ShaderCapabilityFlags.MeshShaders;
            }
            if (!tiers.Any(tier =>
                (tier.MeshShaders || (required & ShaderCapabilityFlags.MeshShaders) == 0) &&
                (tier.RayTracing || (required & ShaderCapabilityFlags.RayTracing) == 0) &&
                (tier.ShaderModel66 || (required & ShaderCapabilityFlags.ShaderModel66) == 0)))
            {
                continue;
            }
            string path = new ShaderPassSource { LogicalPath = extra.LogicalPath }.ResolvePath(target);
            if (!sources.TryReadSource(path, out string source))
            {
                throw new ShaderCookConfigurationException(
                    $"Extra request '{extra.Name}' could not resolve shader source '{path}'.",
                    1,
                    1);
            }
            ShaderFeature features =
                (required.HasFlag(ShaderCapabilityFlags.MeshShaders) ? ShaderFeature.MeshShaders : ShaderFeature.None) |
                (required.HasFlag(ShaderCapabilityFlags.RayTracing) ? ShaderFeature.RayTracing : ShaderFeature.None);
            string profile = required.HasFlag(ShaderCapabilityFlags.ShaderModel66) ? "6_6" :
                ShaderProgramLinker.ResolveMinimumProfile(target, stage, features);
            var compileRequest = new ShaderCompileRequest(
                extra.Name,
                source,
                extra.EntryPoint,
                stage,
                TargetProfile: profile);
            requests.Add(new ShaderSetExtraRequest(compileRequest, required));
        }
        return [.. requests];
    }

    private ShaderSetExtraGeneratedShaderEntry[] CreateExtraGeneratedShaderEntries(
        ShaderCookConfiguration configuration,
        ReadOnlySpan<byte> source)
    {
        List<ShaderSetExtraGeneratedShaderEntry> entries = [];
        foreach (ShaderCookGeneratedShaderEntry extra in configuration.ExtraGeneratedShaderEntries ?? [])
        {
            if ((_gameShaders.Modules.GetValueOrDefault(extra.Module) ?? UiOverlayShaders.FindModule(extra.Module) ??
                BuiltInShaders.FindModule(extra.Module)) is not GeneratedShaderModule module)
            {
                throw CreateConfigError(
                    "extraGeneratedShaderEntries",
                    $"Generated shader module '{extra.Module}' was not found in the game assemblies or renderer.",
                    source);
            }
            if (module!.FindEntry(extra.EntryPoint) is null)
            {
                throw CreateConfigError(
                    "extraGeneratedShaderEntries",
                    $"Generated shader module '{extra.Module}' does not contain entry point '{extra.EntryPoint}'.",
                    source);
            }

            entries.Add(new ShaderSetExtraGeneratedShaderEntry(
                module,
                extra.EntryPoint,
                ParseCapabilities(extra.Requires),
                extra.RequestName,
                extra.Defines));
        }
        return [.. entries];
    }

    private static string ReadSourceDependency(AssetCookContext context, string referencePath)
    {
        AssetCookAggregateInput? input = context.AggregateInputs.FirstOrDefault(candidate =>
            candidate.AssetType == "shader-source" &&
            string.Equals(candidate.ReferencePath, referencePath, StringComparison.Ordinal));
        if (input is null)
        {
            throw new InvalidDataException($"Shader source '{referencePath}' was not resolved from the content directory.");
        }
        return Encoding.UTF8.GetString(input.SourceBytes.Span).TrimStart('\uFEFF');
    }

    private static ShaderSetMaterial FindMaterial(
        string name,
        IReadOnlyDictionary<string, ShaderSetMaterial> materials) =>
        materials.TryGetValue(name, out ShaderSetMaterial material)
            ? material
            : throw new InvalidDataException(
                $"Shader-set extra references unknown material '{name}'. Use the material's source path.");

    private static ShaderFeatureFlags ParseFeatures(string[] names)
    {
        ShaderFeatureFlags features = ShaderFeatureFlags.None;
        foreach (string name in names)
        {
            features |= Enum.Parse<ShaderFeatureFlags>(name, ignoreCase: true);
        }
        return features;
    }

    private static ShaderCapabilityFlags ParseCapabilities(string[]? values)
    {
        ShaderCapabilityFlags flags = ShaderCapabilityFlags.None;
        foreach (string value in values ?? [])
        {
            flags |= Enum.Parse<ShaderCapabilityFlags>(value, ignoreCase: true);
        }
        return flags;
    }

    private IShaderCompiler CreateCompiler(string format)
    {
        if (_compilerFactory is not null)
        {
            return _compilerFactory(format);
        }
        if (format == "wgsl")
        {
            return new WgslSemanticShaderCompiler(_nagaExecutable);
        }
        string? path = _dxcPath;
        if (path is null || !File.Exists(path))
        {
            throw new ShaderCookConfigurationException(
                $"DXC is required to cook the {format} shader archive but was not found at '{path}'. Run 'dotnet restore' to fetch the Microsoft.Direct3D.DXC package, or set AibouDxcExecutable.",
                1,
                1);
        }
        string cache = Path.Combine(Path.GetTempPath(), "aibou-shader-cook-cache", format);
        return format switch
        {
            "dxil" when OperatingSystem.IsWindowsVersionAtLeast(10) =>
                new ReachableHlslCompiler(new DxcShaderCompiler(path, cache, RHIShaderTarget.Hlsl6_6)),
            "dxil" => throw new ShaderCookConfigurationException(
                "DXIL shaders must be cooked on Windows 10 or later.",
                1,
                1),
            "spirv" => new ReachableHlslCompiler(new SpirvDxcShaderCompiler(path, cache)),
            _ => throw new InvalidDataException($"Unsupported shader archive format '{format}'.")
        };
    }

}
