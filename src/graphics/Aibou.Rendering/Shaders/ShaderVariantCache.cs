using System.Diagnostics;
using Aibou.Rhi;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Compiles and caches preprocessed HLSL bytecode or WGSL UTF-8 source modules keyed by <see cref="ShaderVariantKey"/>.
/// </summary>
public sealed class ShaderVariantCache
{
    private static readonly string FallbackStandardWgslSurface = ShaderLibrary.GetGeneratedSurfacePath(ShaderLibrary.StandardTemplateName, wgsl: true);

    private static readonly string[] FeatureDefineNames =
    [
        "AIBOU_SKINNED",
        "AIBOU_MORPH",
        "AIBOU_ALPHA_TEST",
        "AIBOU_DOUBLE_SIDED",
        "AIBOU_NORMAL_MAP",
        "AIBOU_EMISSIVE",
        "AIBOU_INSTANCED",
        "AIBOU_VERTEX_COLOR",
        "AIBOU_METAL_ROUGH_TEX"
    ];

    private static readonly string[] ShadingModelDefineNames =
    [
        "AIBOU_SHADING_PBR",
        "AIBOU_SHADING_MTOON",
        "AIBOU_SHADING_UNLIT",
        "AIBOU_SHADING_CUSTOM"
    ];

    private readonly IShaderCompiler _compiler;
    private readonly ShaderPreprocessor _preprocessor;
    private readonly IShaderSourceProvider _sourceProvider;
    private readonly Func<ushort, ShaderAsset?> _assetLookup;
    private readonly RhiShaderTarget _target;
    private readonly IRhiDevice? _device;
    private readonly bool _useWgsl;
    private readonly Dictionary<ShaderVariantKey, byte[]> _cache = new();
    private readonly HashSet<string> _warnedMissingWgslSurfaces = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets the total number of shader stage compilations performed on cache misses.
    /// </summary>
    public int CompiledCount { get; private set; }

    internal ShaderVariantCache(
        IShaderCompiler compiler,
        ShaderPreprocessor preprocessor,
        IShaderSourceProvider sourceProvider,
        Func<ushort, ShaderAsset?> assetLookup,
        IRhiDevice device)
        : this(compiler, preprocessor, sourceProvider, assetLookup, device.ShaderTarget)
    {
        _device = device;
    }

    /// <summary>
    /// Initializes a new <see cref="ShaderVariantCache"/>.
    /// </summary>
    public ShaderVariantCache(
        IShaderCompiler compiler,
        ShaderPreprocessor preprocessor,
        IShaderSourceProvider sourceProvider,
        Func<ushort, ShaderAsset?> assetLookup,
        RhiShaderTarget target)
    {
        _compiler = compiler ?? throw new ArgumentNullException(nameof(compiler));
        _preprocessor = preprocessor ?? throw new ArgumentNullException(nameof(preprocessor));
        _sourceProvider = sourceProvider ?? throw new ArgumentNullException(nameof(sourceProvider));
        _assetLookup = assetLookup ?? throw new ArgumentNullException(nameof(assetLookup));
        _target = target;
        _useWgsl = target.IsWgsl;
    }

    /// <summary>
    /// Returns cached shader bytecode (or preprocessed WGSL UTF-8 bytes), compiling on a cache miss.
    /// </summary>
    public byte[] GetOrCompile(in ShaderVariantKey key)
    {
        if (_cache.TryGetValue(key, out byte[]? existing))
        {
            return existing;
        }

        byte[] compiled = CompileFresh(key);
        _cache[key] = compiled;
        return compiled;
    }

    /// <summary>
    /// Compiles a shader variant directly without consulting or mutating the cache, used during staged shader reloads.
    /// </summary>
    public byte[] CompileFresh(in ShaderVariantKey key)
    {
        ShaderAsset asset = _assetLookup(key.ShaderId)
            ?? throw new InvalidOperationException($"ShaderAsset id {key.ShaderId} is not registered.");

        ShaderPassSource pass = asset.GetPass(key.Pass)
            ?? throw new InvalidOperationException($"ShaderAsset '{asset.Name}' does not define pass '{key.Pass}'.");
        string sourcePath = pass.ResolvePath(_target);

        string entryPoint = key.Stage switch
        {
            ShaderStage.Vertex => pass.VertexEntryPoint,
            ShaderStage.Pixel => pass.PixelEntryPoint,
            ShaderStage.Mesh => pass.MeshEntryPoint,
            ShaderStage.Amplification => pass.AmplificationEntryPoint ?? "MainAS",
            _ => throw new ArgumentOutOfRangeException(nameof(key))
        };

        if (_device is not null && pass.RequiredFeatures != Aibou.Shaders.ShaderFeature.None)
        {
            GeneratedShaderModuleCompilation.ValidateDeviceCapabilities(entryPoint, key.Stage, pass.RequiredFeatures, _device);
        }
        ShaderCompileResult result;
        if (_compiler is ShaderVariantArchive archive)
        {
            var variant = key;
            string identity = $"pass:{asset.Name}:{sourcePath}:{key.Pass}:{key.Stage}:{entryPoint}:{key.Permutation.Features:X}:{key.Permutation.ShadingModel}";
            result = archive.Resolve(identity, () => Prepare(asset, pass, variant, entryPoint, sourcePath));
        }
        else
        {
            result = _compiler.Compile(Prepare(asset, pass, key, entryPoint, sourcePath));
        }
        CompiledCount++;
        return result.Bytecode;
    }

    private ShaderCompileRequest Prepare(ShaderAsset asset, ShaderPassSource pass, ShaderVariantKey key, string entryPoint, string sourcePath)
    {
        var defineSet = BuildDefineSet(key.Permutation, _target);

        if (_useWgsl)
        {
            string wgslSurface = ResolveWgslSurfacePath(asset);
            var virtualIncludes = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["AibouSurface"] = wgslSurface
            };
            string flattenedWgsl = _preprocessor.Preprocess(
                sourcePath,
                defineSet,
                virtualIncludes,
                emitLineDirectives: false);
            string wgslShaderName = $"{asset.Name.Replace('/', '_')}_{key.Pass}_{key.Stage}_{key.Permutation.Features:X}_{key.Permutation.ShadingModel}";
            return new ShaderCompileRequest(wgslShaderName, flattenedWgsl, entryPoint, key.Stage);
        }

        var hlslIncludes = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(asset.SurfacePath))
        {
            hlslIncludes["AibouSurface"] = ShaderLibrary.ResolveSurfacePath(asset.SurfacePath, wgsl: false);
        }
        string flattenedHlsl = _preprocessor.Preprocess(
            sourcePath,
            defineSet,
            hlslIncludes,
            emitLineDirectives: true);

        var defineDict = new Dictionary<string, string>(defineSet.Count, StringComparer.Ordinal);
        foreach (string d in defineSet)
        {
            defineDict[d] = "1";
        }

        string targetProfile = GeneratedShaderModuleCompilation.GetStableCompileProfile(_target, key.Stage, pass.RequiredFeatures);
        string shaderName = $"{asset.Name.Replace('/', '_')}_{key.Pass}_{key.Stage}_{key.Permutation.Features:X}_{key.Permutation.ShadingModel}";
        return new ShaderCompileRequest(
            shaderName,
            flattenedHlsl,
            entryPoint,
            key.Stage,
            defineDict,
            targetProfile);
    }

    /// <summary>
    /// Removes all cached compiled variants belonging to the specified shader identifier.
    /// </summary>
    /// <param name="shaderId">The numeric shader identifier to evict.</param>
    /// <returns>The number of cached shader variants removed.</returns>
    public int InvalidateShader(ushort shaderId)
    {
        List<ShaderVariantKey>? toRemove = null;
        foreach (var key in _cache.Keys)
        {
            if (key.ShaderId == shaderId)
            {
                toRemove ??= new List<ShaderVariantKey>();
                toRemove.Add(key);
            }
        }

        if (toRemove is null)
        {
            return 0;
        }

        for (int i = 0; i < toRemove.Count; i++)
        {
            _cache.Remove(toRemove[i]);
        }

        return toRemove.Count;
    }

    /// <summary>
    /// Clears all cached compiled shader variants.
    /// </summary>
    public void Clear() => _cache.Clear();

    /// <summary>
    /// Builds the set of preprocessor macro names active for the given <paramref name="permutation"/>.
    /// </summary>
    public static HashSet<string> BuildDefineSet(in ShaderPermutationKey permutation, RhiShaderTarget target)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (target.IsWgsl)
        {
            set.Add("AIBOU_WEBGPU");
        }

        uint bits = permutation.Features;
        for (int i = 0; i < FeatureDefineNames.Length; i++)
        {
            if ((bits & (1u << i)) != 0u)
            {
                set.Add(FeatureDefineNames[i]);
            }
        }

        int sm = permutation.ShadingModel & 0x3;
        set.Add(ShadingModelDefineNames[sm]);
        return set;
    }

    private string ResolveWgslSurfacePath(ShaderAsset asset)
    {
        string? surfacePath = !string.IsNullOrEmpty(asset.SurfacePath)
            ? ShaderLibrary.ResolveSurfacePath(asset.SurfacePath, wgsl: true)
            : null;
        if (surfacePath is not null && _sourceProvider.TryReadSource(surfacePath, out _))
        {
            return surfacePath;
        }

        if (surfacePath is not null && _warnedMissingWgslSurfaces.Add(asset.Name))
        {
            Trace.TraceWarning(
                $"Aibou WGSL shader '{asset.Name}' has no WGSL surface at '{surfacePath}'; falling back to '{FallbackStandardWgslSurface}'.");
        }

        return FallbackStandardWgslSurface;
    }
}
