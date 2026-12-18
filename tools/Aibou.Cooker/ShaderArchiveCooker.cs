using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Cooking;
using Aibou.Content.Materials;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Shaders.Graph;
using Aibou.Rhi.Vulkan;
using Aibou.Rhi.WebGpu;
using Aibou.Shaders.Cooker;
using Aibou.Shaders.Generated;

namespace Aibou.Cooker;

internal sealed class ShaderCookConfiguration
{
    [JsonPropertyName("renderer")]
    public RendererOptions Renderer { get; set; } = new() { UseDefault3DPasses = false };

    [JsonPropertyName("tiers")]
    public ShaderCookTier[]? Tiers { get; set; }

    [JsonPropertyName("sourceOverrides")]
    public Dictionary<string, string>? SourceOverrides { get; set; }

    [JsonPropertyName("extraRequests")]
    public ShaderCookExtraRequest[]? ExtraRequests { get; set; }

    [JsonPropertyName("extraPipelineVariants")]
    public ShaderCookExtraPipeline[]? ExtraPipelineVariants { get; set; }

    [JsonPropertyName("extraShaderVariants")]
    public ShaderCookExtraShader[]? ExtraShaderVariants { get; set; }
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
    public string? HlslSource { get; set; }
    public string? HlslSourceFile { get; set; }
    public string? WgslSource { get; set; }
    public string? WgslSourceFile { get; set; }
    public string EntryPoint { get; set; } = string.Empty;
    public string Stage { get; set; } = string.Empty;
    public string? TargetProfile { get; set; }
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

internal sealed class ShaderArchiveCooker : IAssetCooker
{
    public const string ConfigurationExtension = ".aiboushaders";
    public const string ArchivePath = "Shaders/shaders.bin";
    private const string DefaultSourcePath = "Aibou.Default.aiboushaders";
    private const ShaderFeatureFlags BuiltInFeatures =
        ShaderFeatureFlags.Skinned |
        ShaderFeatureFlags.Morph |
        ShaderFeatureFlags.AlphaTest |
        ShaderFeatureFlags.DoubleSided |
        ShaderFeatureFlags.NormalMap |
        ShaderFeatureFlags.Emissive |
        ShaderFeatureFlags.MetalRoughTex;

    private readonly string? _dxcPath;

    public string Name => nameof(ShaderArchiveCooker);
    public string AssetType => "shader-archive";
    public int Version => 1;
    private static bool IsSyntheticSourcePath(string path) =>
        string.Equals(path, DefaultSourcePath, StringComparison.Ordinal);

    public ShaderArchiveCooker(string? dxcPath)
    {
        _dxcPath = string.IsNullOrWhiteSpace(dxcPath) ? null : Path.GetFullPath(dxcPath);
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

        foreach (ShaderCookExtraRequest request in configuration.ExtraRequests ?? [])
        {
            foreach (string? path in new[] { request.HlslSourceFile, request.WgslSourceFile })
            {
                if (!string.IsNullOrWhiteSpace(path))
                {
                    (int line, int column) = FindJsonValueLocation(sourceBytes, path);
                    dependencies.Add(new AssetCookDependency(path, "shader-source", line, column));
                }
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
        byte[] sourceBytes = IsSyntheticSourcePath(context.SourceRelativePath)
            ? "{}"u8.ToArray()
            : await File.ReadAllBytesAsync(context.SourcePath, cancellationToken).ConfigureAwait(false);
        ShaderCookConfiguration configuration = ParseConfiguration(sourceBytes);
        string[] materialPaths = GetProperty(context, "shader.materialPaths")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        List<(string Path, MaterialAssetDto Dto, AibouMaterial Material)> materials = [];
        foreach (string path in materialPaths.OrderBy(static path => path, StringComparer.Ordinal))
        {
            byte[] materialBytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            MaterialAssetDto dto = JsonSerializer.Deserialize(materialBytes, MaterialJsonContext.Default.MaterialAssetDto)
                ?? throw new InvalidDataException($"Material '{path}' is empty.");
            MaterialAssetValidator.Validate(dto);
            AibouMaterial material = MaterialAssetValidator.ToMaterial(dto, Path.GetFileNameWithoutExtension(path));
            if (dto.Textures is not null)
            {
                uint handle = 1;
                foreach ((string name, string uri) in dto.Textures.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
                {
                    if (!string.IsNullOrWhiteSpace(uri))
                    {
                        material.SetTexture(name, new AssetHandle<AibouTexture>(handle++, 1));
                    }
                }
            }
            materials.Add((path, dto, material));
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
        RhiShaderTarget shaderTarget = isWeb ? RhiShaderTarget.Wgsl : RhiShaderTarget.Hlsl6_6;
        string format = target switch
        {
            "windows" => "dxil",
            "linux" => "spirv",
            "web" => "wgsl",
            _ => throw new InvalidDataException($"Unsupported shader cook target '{target}'.")
        };
        IShaderSourceProvider sources = CreateSourceProvider(context.SourcePath, configuration, emitter);
        ShaderAsset[] shaders = CreateBuiltInShaders();
        var shaderByTemplate = shaders.ToDictionary(static shader => shader.Name, StringComparer.OrdinalIgnoreCase);
        ShaderSetMaterial[] shaderMaterials = materials.Select(item =>
        {
            if (!shaderByTemplate.TryGetValue(item.Dto.Template ?? string.Empty, out ShaderAsset? shader))
            {
                throw new InvalidDataException(
                    $"Material '{item.Path}' uses unsupported shader template '{item.Dto.Template}'.");
            }
            return ShaderSetMaterial.FromMaterial(item.Path, shader, item.Material);
        }).ToArray();

        RendererOptions options = configuration.Renderer ?? new RendererOptions { UseDefault3DPasses = false };
        ShaderCookTier[] tierDeclarations = configuration.Tiers ?? DefaultTiers(isWeb);
        ValidateTierCoverage(tierDeclarations, isWeb, sourceBytes);
        RendererShaderTier[] tiers = tierDeclarations
            .Select(static tier => new RendererShaderTier(tier.Name, tier.MeshShaders, tier.RayTracing, tier.ShaderModel66))
            .ToArray();
        ShaderSetExtraRequest[] extras = await CreateExtraRequestsAsync(
            context.SourcePath,
            configuration,
            shaderTarget,
            cancellationToken).ConfigureAwait(false);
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
            extraRequests: extras);

        IShaderCompiler compiler = CreateCompiler(format, context);
        byte[] archive = ShaderSetCooker.Cook(set, format, shaderTarget, sources, compiler);
        await File.WriteAllBytesAsync(context.OutputPath, archive, cancellationToken).ConfigureAwait(false);
        return new AssetCookResult(context.SourceRelativePath, context.OutputRelativePath, sourceBytes.LongLength, archive.LongLength, false, Name);
    }

    internal string GetDxcCacheIdentity()
    {
        if (_dxcPath is null || !File.Exists(_dxcPath))
        {
            return _dxcPath ?? "missing";
        }
        using FileStream stream = File.OpenRead(_dxcPath);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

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
                string.IsNullOrWhiteSpace(extra.HlslSource) == string.IsNullOrWhiteSpace(extra.HlslSourceFile) ||
                string.IsNullOrWhiteSpace(extra.WgslSource) == string.IsNullOrWhiteSpace(extra.WgslSourceFile))
            {
                throw CreateConfigError("extraRequests", "Each extra request needs a name, entryPoint, valid stage, and exactly one HLSL source and one WGSL source (inline or file).", source);
            }
            if (extra.Requires is not null && extra.Requires.Any(static value =>
                    !Enum.TryParse(value, ignoreCase: true, out ShaderCapabilityFlags capability) ||
                    capability == ShaderCapabilityFlags.None ||
                    !Enum.IsDefined(capability)))
            {
                throw CreateConfigError("extraRequests", "Extra request requirements must be MeshShaders, RayTracing, or ShaderModel66.", source);
            }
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

    private static IShaderSourceProvider CreateSourceProvider(
        string configPath,
        ShaderCookConfiguration configuration,
        IShaderGraphEmitter emitter)
    {
        InMemoryShaderSourceProvider generatedSurfaces = new();
        foreach ((string name, string hlslPath, string wgslPath) in BuiltInSurfacePaths)
        {
            ShaderGraphCompilation compilation = ShaderGraphCompiler.Compile(
                name switch
                {
                    "Aibou/Standard" => BuiltInShaderGraphs.StandardPbr(),
                    "Aibou/MToon" => BuiltInShaderGraphs.MToon(),
                    _ => BuiltInShaderGraphs.Unlit()
                },
                emitter);
            if (!string.IsNullOrEmpty(compilation.Hlsl))
            {
                generatedSurfaces.SetSource(hlslPath, compilation.Hlsl);
            }
            if (!string.IsNullOrEmpty(compilation.Wgsl))
            {
                generatedSurfaces.SetSource(wgslPath, compilation.Wgsl);
            }
        }

        InMemoryShaderSourceProvider sourceOverrides = new();
        if (configuration.SourceOverrides is not null)
        {
            foreach ((string logicalPath, string relativePath) in configuration.SourceOverrides.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
            {
                string sourcePath = ResolveRelativeToConfig(configPath, relativePath);
                sourceOverrides.SetSource(logicalPath, File.ReadAllText(sourcePath));
            }
        }

        return new CompositeShaderSourceProvider(
            sourceOverrides,
            generatedSurfaces,
            new GeneratedShaderSourceProvider(),
            new EmbeddedShaderSourceProvider());
    }

    private static readonly (string Name, string Hlsl, string Wgsl)[] BuiltInSurfacePaths =
    [
        ("Aibou/Standard", ShaderLibrary.GetGeneratedSurfacePath("Aibou/Standard", wgsl: false), ShaderLibrary.GetGeneratedSurfacePath("Aibou/Standard", wgsl: true)),
        ("Aibou/MToon", ShaderLibrary.GetGeneratedSurfacePath("Aibou/MToon", wgsl: false), ShaderLibrary.GetGeneratedSurfacePath("Aibou/MToon", wgsl: true)),
        ("Aibou/Unlit", ShaderLibrary.GetGeneratedSurfacePath("Aibou/Unlit", wgsl: false), ShaderLibrary.GetGeneratedSurfacePath("Aibou/Unlit", wgsl: true))
    ];

    private static ShaderAsset[] CreateBuiltInShaders()
    {
        ShaderAsset[] shaders =
        [
            new(1, ShaderLibrary.StandardTemplateName, BuiltInFeatures, ShadingModelId.Pbr, BuiltInSurfacePaths[0].Hlsl, BuiltInSurfacePaths[0].Wgsl),
            new(2, ShaderLibrary.MToonTemplateName, BuiltInFeatures, ShadingModelId.MToon, BuiltInSurfacePaths[1].Hlsl, BuiltInSurfacePaths[1].Wgsl),
            new(3, ShaderLibrary.UnlitTemplateName, BuiltInFeatures, ShadingModelId.Unlit, BuiltInSurfacePaths[2].Hlsl, BuiltInSurfacePaths[2].Wgsl)
        ];
        foreach (ShaderAsset shader in shaders)
        {
            SetBuiltInPasses(shader);
        }
        return shaders;
    }

    private static void SetBuiltInPasses(ShaderAsset asset)
    {
        asset.SetPass(ShaderPassId.ForwardMain, new ShaderPassSource { HlslPath = "Hlsl/Passes/ForwardMain.hlsl", WgslPath = "Wgsl/Passes/ForwardMain.wgsl", VertexEntryPoint = "MainVS", PixelEntryPoint = "MainPS" });
        asset.SetPass(ShaderPassId.Transparent, new ShaderPassSource { HlslPath = "Hlsl/Passes/Transparent.hlsl", WgslPath = "Wgsl/Passes/Transparent.wgsl", VertexEntryPoint = "MainVS", PixelEntryPoint = "TransparentPS" });
        asset.SetPass(ShaderPassId.ShadowCaster, new ShaderPassSource { HlslPath = "Hlsl/Passes/ShadowCaster.hlsl", WgslPath = "Wgsl/Passes/ShadowCaster.wgsl", VertexEntryPoint = "ShadowVS", PixelEntryPoint = "ShadowAlphaPS" });
        asset.SetPass(ShaderPassId.DepthPrePass, new ShaderPassSource { HlslPath = "Hlsl/Passes/DepthPrePass.hlsl", WgslPath = "Wgsl/Passes/DepthPrePass.wgsl", VertexEntryPoint = "DepthVS", PixelEntryPoint = "DepthPS" });
        asset.SetPass(ShaderPassId.RsmCaster, new ShaderPassSource { HlslPath = "Hlsl/Passes/RsmCaster.hlsl", WgslPath = "Wgsl/Passes/RsmCaster.wgsl", VertexEntryPoint = "RsmVS", PixelEntryPoint = "RsmPS" });
        asset.SetPass(ShaderPassId.MeshletForward, new ShaderPassSource { HlslPath = "Hlsl/Passes/MeshletForward.hlsl", WgslPath = string.Empty, AmplificationEntryPoint = "MainAS", MeshEntryPoint = "MainMS", PixelEntryPoint = "MainPS" });
        asset.SetPass(ShaderPassId.Outline, new ShaderPassSource { HlslPath = "Hlsl/Passes/Outline.hlsl", WgslPath = "Wgsl/Passes/Outline.wgsl", VertexEntryPoint = "OutlineVS", PixelEntryPoint = "OutlinePS" });
    }

    private static async Task<ShaderSetExtraRequest[]> CreateExtraRequestsAsync(
        string configPath,
        ShaderCookConfiguration configuration,
        RhiShaderTarget target,
        CancellationToken cancellationToken)
    {
        List<ShaderSetExtraRequest> requests = [];
        foreach (ShaderCookExtraRequest extra in configuration.ExtraRequests ?? [])
        {
            string? sourceFile = target.IsWgsl ? extra.WgslSourceFile : extra.HlslSourceFile;
            string source = target.IsWgsl
                ? extra.WgslSource ?? await File.ReadAllTextAsync(ResolveRelativeToConfig(configPath, sourceFile!), cancellationToken).ConfigureAwait(false)
                : extra.HlslSource ?? await File.ReadAllTextAsync(ResolveRelativeToConfig(configPath, sourceFile!), cancellationToken).ConfigureAwait(false);
            if (sourceFile is not null &&
                !sourceFile.EndsWith(target.IsWgsl ? ".wgsl" : ".hlsl", StringComparison.OrdinalIgnoreCase))
            {
                throw new ShaderCookConfigurationException(
                    $"Extra request '{extra.Name}' sourceFile extension does not match the { (target.IsWgsl ? "WGSL" : "HLSL") } target.",
                    1,
                    1);
            }
            var compileRequest = new ShaderCompileRequest(
                extra.Name,
                source,
                extra.EntryPoint,
                Enum.Parse<ShaderStage>(extra.Stage, ignoreCase: true),
                TargetProfile: extra.TargetProfile ?? string.Empty);
            requests.Add(new ShaderSetExtraRequest(compileRequest, ParseCapabilities(extra.Requires)));
        }
        return [.. requests];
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

    private IShaderCompiler CreateCompiler(string format, AssetCookContext context)
    {
        if (format == "wgsl")
        {
            return new PrecompiledWgslShaderCompiler();
        }
        string? path = _dxcPath;
        if (path is null || !File.Exists(path))
        {
            throw new FileNotFoundException(
                $"DXC is required to cook the {format} shader archive, but was not found at '{path ?? "(no SDK path supplied)"}'. Restore Aibou.Sdk and ensure AibouSdkToolsDirectory points to its tools\\dxc package contents.");
        }
        string cache = Path.Combine(Path.GetTempPath(), "aibou-shader-cook-cache", format);
        return format switch
        {
            "dxil" when OperatingSystem.IsWindowsVersionAtLeast(10) =>
                new DxcShaderCompiler(path, cache, RhiShaderTarget.Hlsl6_6),
            "dxil" => throw new PlatformNotSupportedException("DXIL shaders must be cooked on Windows 10 or later."),
            "spirv" => new SpirvDxcShaderCompiler(path, cache),
            _ => throw new InvalidDataException($"Unsupported shader archive format '{format}'.")
        };
    }

    private static string GetProperty(AssetCookContext context, string name) =>
        context.Properties is not null && context.Properties.TryGetValue(name, out string? value)
            ? value
            : string.Empty;

    private static string ResolveRelativeToConfig(string configPath, string relativePath)
    {
        if (Path.IsPathRooted(relativePath))
        {
            throw new InvalidDataException($"Shader source path '{relativePath}' must be relative to the configuration file.");
        }
        return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(configPath)!, relativePath));
    }
}
