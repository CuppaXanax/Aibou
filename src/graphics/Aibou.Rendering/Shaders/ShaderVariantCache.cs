using Aibou.RHI;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Compiles and caches preprocessed HLSL bytecode or WGSL UTF-8 source modules keyed by <see cref="ShaderVariantKey"/>.
/// </summary>
public sealed class ShaderVariantCache
{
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
        "AIBOU_METAL_ROUGH_TEX",
        "AIBOU_STANDARD_PBR",
        "AIBOU_SIMPLE_POINTS",
        "AIBOU_LIT_TOON",
        "AIBOU_DEFERRED"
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
    private readonly RHIShaderTarget _target;
    private readonly IRHIDevice? _device;
    private readonly bool _useWgsl;
    private readonly Dictionary<ShaderVariantKey, byte[]> _cache = new();
    private readonly Dictionary<ShaderVariantKey, HashSet<string>> _dependencies = new();

    /// <summary>
    /// Gets the total number of shader stage compilations performed on cache misses.
    /// </summary>
    public int CompiledCount { get; private set; }

    internal ShaderVariantCache(
        IShaderCompiler compiler,
        ShaderPreprocessor preprocessor,
        IShaderSourceProvider sourceProvider,
        Func<ushort, ShaderAsset?> assetLookup,
        IRHIDevice device)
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
        RHIShaderTarget target)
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
        ShaderStageRequest linkedStage = ShaderProgramLinker.ResolveStage(key.Pass, pass, in key.Permutation, key.Stage);
        string sourcePath = ShaderProgramLinker.ResolveSourcePath(pass, _target);
        string entryPoint = linkedStage.EntryPoint;
        string targetProfile = ShaderProgramLinker.ResolveMinimumProfile(_target, key.Stage, pass.RequiredFeatures);
        HashSet<string> defineSet = BuildDefineSet(key.Permutation, _target);
        ShaderProgramLinker.AddSurfaceHookDefines(asset, key.Pass, _target, defineSet);
        IReadOnlyDictionary<string, string>? compileDefines = BuildCompileDefines(defineSet, _useWgsl);
        ShaderProgramKey? programKey =
            ShaderProgramLinker.CreateProgramKey(asset, key.Pass, pass, in key.Permutation, _target, targetProfile);
        ShaderVariantKey variant = key;
        var dependencyPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            EmbeddedShaderSourceProvider.NormalizePath(sourcePath)
        };
        if (!string.IsNullOrWhiteSpace(asset.SurfacePath))
        {
            dependencyPaths.Add(ShaderLibrary.ResolveSurfacePath(asset.SurfacePath, _target.IsWgsl));
        }
        if (ShaderProgramLinker.HasSurfaceHooks(asset) &&
            !string.IsNullOrWhiteSpace(asset.SurfaceModulePath))
        {
            dependencyPaths.Add(ShaderLibrary.ResolveSurfacePath(asset.SurfaceModulePath, _target.IsWgsl));
        }

        ShaderCompileRequest PrepareRequest() =>
            Prepare(asset, variant, entryPoint, sourcePath, targetProfile, defineSet, compileDefines, programKey, dependencyPaths);

        if (_device is not null)
        {
            Aibou.Shaders.ShaderEntryCompiler.ValidateDeviceCapabilities(entryPoint, key.Stage, pass.RequiredFeatures, _device);
        }
        ShaderCompileResult result;
        if (_compiler is ShaderVariantArchive archive)
        {
            if (programKey is not null)
            {
                result = archive.Resolve(programKey, key.Stage, entryPoint, compileDefines, PrepareRequest);
            }
            else
            {
                string? surfaceFingerprint = _target.IsWgsl
                    ? asset.WgslSurfaceFingerprint
                    : _target.IsHlsl
                        ? asset.HlslSurfaceFingerprint
                        : null;
                string? moduleFingerprint = _target.IsWgsl
                    ? asset.WgslSurfaceModuleFingerprint
                    : _target.IsHlsl
                        ? asset.HlslSurfaceModuleFingerprint
                        : null;
                if (ShaderProgramLinker.HasSurfaceHooks(asset) && moduleFingerprint is null)
                {
                    throw new InvalidOperationException(
                        $"Shader asset '{asset.Name}' has no target-specific generated surface module fingerprint for '{_target.Language}'.");
                }

                string identity = ShaderProgramLinker.HasSurfaceHooks(asset)
                    ? FormattableString.Invariant(
                        $"pass:{asset.Name}:{sourcePath}:{key.Pass}:{key.Stage}:{entryPoint}:{key.Permutation.Features:X}:{key.Permutation.ShadingModel}:{targetProfile}:surface={surfaceFingerprint}:modulePath={asset.SurfaceModulePath}:module={moduleFingerprint}:modifier={asset.MaxDisplacement > 0.0f}:coverage={asset.HasCoverage}:maxDisplacement={asset.MaxDisplacement:R}:evaluator={asset.HasEvaluator}:lightEvaluator={asset.HasLightEvaluator}:surfaceLighting={asset.HasSurfaceLighting}")
                    : $"pass:{asset.Name}:{sourcePath}:{key.Pass}:{key.Stage}:{entryPoint}:{key.Permutation.Features:X}:{key.Permutation.ShadingModel}:{targetProfile}";
                result = archive.Resolve(identity, PrepareRequest);
            }
        }
        else
        {
            result = _compiler.Compile(PrepareRequest());
        }
        _dependencies[key] = dependencyPaths;
        CompiledCount++;
        return result.Bytecode;
    }

    private ShaderCompileRequest Prepare(
        ShaderAsset asset,
        ShaderVariantKey key,
        string entryPoint,
        string sourcePath,
        string targetProfile,
        HashSet<string> defineSet,
        IReadOnlyDictionary<string, string>? compileDefines,
        ShaderProgramKey? programKey,
        HashSet<string> dependencyPaths)
    {
        if (_useWgsl)
        {
            IReadOnlyDictionary<string, string> virtualIncludes =
                ShaderProgramLinker.ResolveSurfaceIncludes(asset, _target, key.Pass);
            string flattenedWgsl = _preprocessor.PreprocessWithDependencies(
                sourcePath,
                defineSet,
                virtualIncludes,
                emitLineDirectives: false,
                out IReadOnlyCollection<string> wgslDependencies);
            dependencyPaths.UnionWith(wgslDependencies);
            EnsureSurfaceModuleConsumed(asset, key.Pass, wgslDependencies);
            string wgslShaderName = $"{asset.Name.Replace('/', '_')}_{key.Pass}_{key.Stage}_{key.Permutation.Features:X}_{key.Permutation.ShadingModel}";
            return new ShaderCompileRequest(
                wgslShaderName,
                flattenedWgsl,
                entryPoint,
                key.Stage,
                compileDefines,
                targetProfile,
                programKey);
        }

        IReadOnlyDictionary<string, string> hlslIncludes =
            ShaderProgramLinker.ResolveSurfaceIncludes(asset, _target, key.Pass);
        string flattenedHlsl = _preprocessor.PreprocessWithDependencies(
            sourcePath,
            defineSet,
            hlslIncludes,
            emitLineDirectives: true,
            out IReadOnlyCollection<string> hlslDependencies);
        dependencyPaths.UnionWith(hlslDependencies);
        EnsureSurfaceModuleConsumed(asset, key.Pass, hlslDependencies);

        string shaderName = $"{asset.Name.Replace('/', '_')}_{key.Pass}_{key.Stage}_{key.Permutation.Features:X}_{key.Permutation.ShadingModel}";
        return new ShaderCompileRequest(
            shaderName,
            flattenedHlsl,
            entryPoint,
            key.Stage,
            compileDefines,
            targetProfile,
            programKey);
    }

    private void EnsureSurfaceModuleConsumed(
        ShaderAsset asset,
        ShaderPassId passId,
        IReadOnlyCollection<string> dependencies)
    {
        if (!ShaderProgramLinker.HasSurfaceHooks(asset))
        {
            return;
        }

        string modulePath = ShaderLibrary.ResolveSurfacePath(asset.SurfaceModulePath!, _target.IsWgsl);
        if (!dependencies.Contains(modulePath, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Shader asset '{asset.Name}' declares surface hooks, but pass '{passId}' does not include <AibouSurfaceModule>.");
        }
    }

    private static Dictionary<string, string>? BuildCompileDefines(
        HashSet<string> defineSet,
        bool useWgsl)
    {
        if (useWgsl)
        {
            return null;
        }

        var defineDictionary = new Dictionary<string, string>(defineSet.Count, StringComparer.Ordinal);
        foreach (string define in defineSet)
        {
            defineDictionary[define] = "1";
        }

        return defineDictionary;
    }

    /// <summary>
    /// Removes all cached compiled variants belonging to the specified shader identifier.
    /// </summary>
    /// <param name="shaderId">The numeric shader identifier to evict.</param>
    /// <returns>The number of cached shader variants removed.</returns>
    public int InvalidateShader(ushort shaderId)
    {
        List<ShaderVariantKey>? toRemove = null;
        foreach (var key in _dependencies.Keys)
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
            _dependencies.Remove(toRemove[i]);
        }

        return toRemove.Count;
    }

    internal int InvalidateDependencies(IReadOnlySet<string> logicalPaths)
    {
        List<ShaderVariantKey>? toRemove = null;
        foreach (var entry in _dependencies)
        {
            if (entry.Value.Overlaps(logicalPaths))
            {
                toRemove ??= new List<ShaderVariantKey>();
                toRemove.Add(entry.Key);
            }
        }

        if (toRemove is null)
        {
            return 0;
        }

        for (int i = 0; i < toRemove.Count; i++)
        {
            _cache.Remove(toRemove[i]);
            _dependencies.Remove(toRemove[i]);
        }

        return toRemove.Count;
    }

    internal void CommitDependencyInvalidation(
        IReadOnlySet<string> logicalPaths,
        Dictionary<ShaderVariantKey, HashSet<string>> previousDependencies,
        IReadOnlySet<ShaderVariantKey> refreshedKeys)
    {
        foreach (var entry in previousDependencies)
        {
            if (!entry.Value.Overlaps(logicalPaths))
            {
                continue;
            }

            _cache.Remove(entry.Key);
            if (!refreshedKeys.Contains(entry.Key))
            {
                _dependencies.Remove(entry.Key);
            }
        }
    }

    internal void CommitShaderInvalidation(
        ushort shaderId,
        IReadOnlySet<ShaderVariantKey> refreshedKeys)
    {
        List<ShaderVariantKey>? toRemove = null;
        foreach (ShaderVariantKey key in _dependencies.Keys)
        {
            if (key.ShaderId != shaderId)
            {
                continue;
            }

            _cache.Remove(key);
            if (!refreshedKeys.Contains(key))
            {
                toRemove ??= new List<ShaderVariantKey>();
                toRemove.Add(key);
            }
        }

        if (toRemove is null)
        {
            return;
        }

        for (int i = 0; i < toRemove.Count; i++)
        {
            _cache.Remove(toRemove[i]);
            _dependencies.Remove(toRemove[i]);
        }
    }

    internal void CommitReload(IReadOnlySet<ShaderVariantKey> refreshedKeys)
    {
        _cache.Clear();
        List<ShaderVariantKey>? toRemove = null;
        foreach (ShaderVariantKey key in _dependencies.Keys)
        {
            if (!refreshedKeys.Contains(key))
            {
                toRemove ??= new List<ShaderVariantKey>();
                toRemove.Add(key);
            }
        }

        if (toRemove is null)
        {
            return;
        }

        for (int i = 0; i < toRemove.Count; i++)
        {
            _dependencies.Remove(toRemove[i]);
        }
    }

    internal bool UsesDependency(ShaderVariantKey key, IReadOnlySet<string> logicalPaths) =>
        _dependencies.TryGetValue(key, out HashSet<string>? dependencies)
        && dependencies.Overlaps(logicalPaths);

    internal Dictionary<ShaderVariantKey, HashSet<string>> CaptureDependencyState()
    {
        var snapshot = new Dictionary<ShaderVariantKey, HashSet<string>>(_dependencies.Count);
        foreach (var entry in _dependencies)
        {
            snapshot.Add(entry.Key, new HashSet<string>(entry.Value, StringComparer.OrdinalIgnoreCase));
        }

        return snapshot;
    }

    internal void RestoreDependencyState(Dictionary<ShaderVariantKey, HashSet<string>> snapshot)
    {
        _dependencies.Clear();
        foreach (var entry in snapshot)
        {
            _dependencies.Add(entry.Key, entry.Value);
        }
    }

    /// <summary>
    /// Clears all cached compiled shader variants.
    /// </summary>
    public void Clear()
    {
        _cache.Clear();
        _dependencies.Clear();
    }

    /// <summary>
    /// Builds the set of preprocessor macro names active for the given <paramref name="permutation"/>.
    /// </summary>
    public static HashSet<string> BuildDefineSet(in ShaderPermutationKey permutation, RHIShaderTarget target)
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
}
