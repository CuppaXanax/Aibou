using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Content.Assets;
using Aibou.Rhi;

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

    private static readonly RhiVertexElement[] StandardVertexLayout =
    [
        new("POSITION", 0, RhiVertexFormat.Float3, 0, Location: 0),
        new("NORMAL", 0, RhiVertexFormat.Float3, 12, Location: 1),
        new("TEXCOORD", 0, RhiVertexFormat.Float2, 24, Location: 2),
        new("TANGENT", 0, RhiVertexFormat.Float4, 32, Location: 3),
        new("BLENDINDICES", 0, RhiVertexFormat.UInt4, 48, Location: 4),
        new("BLENDWEIGHT", 0, RhiVertexFormat.Float4, 64, Location: 5),
        new("COLOR", 0, RhiVertexFormat.Float4, 80, Location: 6),
        new("TEXCOORD", 1, RhiVertexFormat.Float2, 96, Location: 7)
    ];

    private static readonly RhiFormat[] ForwardMainFormats =
    [
        RhiFormat.R16G16B16A16_Float,
        RhiFormat.R16G16_Float,
        RhiFormat.R16G16B16A16_Float,
        RhiFormat.R16G16B16A16_Float
    ];

    private static readonly RhiFormat[] TransparentFormats =
    [
        RhiFormat.R16G16B16A16_Float
    ];

    private static readonly RhiFormat[] DepthPrePassFormats = [RhiFormat.R32_Float];

    private static readonly RhiFormat[] RsmFormats =
    [
        RhiFormat.R8G8B8A8_UNorm,
        RhiFormat.R8G8B8A8_UNorm,
        RhiFormat.R16G16B16A16_Float
    ];

    private readonly IRhiDevice _device;
    private readonly ShaderVariantCache _shaderCache;
    private readonly Func<ushort, ShaderAsset?> _assetLookup;
    private Dictionary<PipelineVariantKey, RhiPipelineHandle> _pipelines = new();
    private readonly List<string> _lastReloadErrors = new();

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

    internal bool IsVerificationMode => _shaderCache.IsVerificationMode;

    /// <summary>
    /// Gets the compilation errors recorded by the most recent <see cref="Reload"/> or <see cref="InvalidateShader"/> attempt, or empty if the reload succeeded.
    /// </summary>
    public IReadOnlyList<string> LastReloadErrors => _lastReloadErrors;

    /// <summary>
    /// Gets the first compilation error message from the most recent reload or invalidation attempt, or <see langword="null"/> if it succeeded.
    /// </summary>
    public string? LastReloadError { get; private set; }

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
        IRhiDevice device,
        ShaderVariantCache shaderCache,
        Func<ushort, ShaderAsset?> assetLookup)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        _shaderCache = shaderCache ?? throw new ArgumentNullException(nameof(shaderCache));
        _assetLookup = assetLookup ?? throw new ArgumentNullException(nameof(assetLookup));
    }

    /// <summary>
    /// Looks up a compiled pipeline handle with zero managed allocations on a cache hit, compiling and inserting on a miss.
    /// </summary>
    public RhiPipelineHandle Get(in PipelineVariantKey key)
    {
        ref RhiPipelineHandle existing = ref CollectionsMarshal.GetValueRefOrNullRef(_pipelines, key);
        if (!System.Runtime.CompilerServices.Unsafe.IsNullRef(ref existing))
        {
            return existing;
        }

        MissCount++;
        RhiPipelineHandle created = CreatePipeline(in key, useCache: true);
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

        if (_pipelines.Count == 0)
        {
            _shaderCache.Clear();
            return true;
        }

        var staged = new Dictionary<PipelineVariantKey, RhiPipelineHandle>(_pipelines.Count);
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
            return false;
        }

        var oldPipelines = _pipelines;
        _pipelines = staged;
        _shaderCache.Clear();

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

        var staged = new Dictionary<PipelineVariantKey, RhiPipelineHandle>(matchingKeys.Count);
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
            return 0;
        }

        _shaderCache.InvalidateShader(shaderId);

        int swapped = 0;
        foreach (var kv in staged)
        {
            RhiPipelineHandle oldHandle = _pipelines[kv.Key];
            _pipelines[kv.Key] = kv.Value;
            if (oldHandle.IsValid)
            {
                _device.DestroyPipeline(oldHandle);
            }
            swapped++;
        }

        return swapped;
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

    private RhiPipelineHandle CreatePipeline(in PipelineVariantKey key, bool useCache)
    {
        ShaderAsset asset = _assetLookup(key.ShaderId)
            ?? throw new InvalidOperationException($"ShaderAsset id {key.ShaderId} is not registered.");
        ShaderPassSource pass = asset.GetPass(key.Pass)
            ?? throw new InvalidOperationException($"ShaderAsset '{asset.Name}' does not define pass '{key.Pass}'.");

        (RhiFormat[] colorFormats, RhiFormat depthFormat) = ResolveTargetFormats(key.TargetLayoutId);

        if (key.Pass == ShaderPassId.MeshletForward)
        {
            byte[] asBytes = Array.Empty<byte>();
            if (!string.IsNullOrEmpty(pass.AmplificationEntryPoint))
            {
                var asKey = new ShaderVariantKey(key.ShaderId, key.Pass, ShaderStage.Amplification, key.Permutation);
                asBytes = useCache ? _shaderCache.GetOrCompile(in asKey) : _shaderCache.CompileFresh(in asKey);
            }

            var msKey = new ShaderVariantKey(key.ShaderId, key.Pass, ShaderStage.Mesh, key.Permutation);
            byte[] msBytes = useCache ? _shaderCache.GetOrCompile(in msKey) : _shaderCache.CompileFresh(in msKey);

            byte[] meshPsBytes = Array.Empty<byte>();
            if (!string.IsNullOrEmpty(pass.PixelEntryPoint))
            {
                var meshPsKey = new ShaderVariantKey(key.ShaderId, key.Pass, ShaderStage.Pixel, key.Permutation);
                meshPsBytes = useCache ? _shaderCache.GetOrCompile(in meshPsKey) : _shaderCache.CompileFresh(in meshPsKey);
            }
            if (_shaderCache.IsVerificationMode &&
                ((!string.IsNullOrEmpty(pass.AmplificationEntryPoint) && asBytes.Length == 0) || msBytes.Length == 0 ||
                 (!string.IsNullOrEmpty(pass.PixelEntryPoint) && meshPsBytes.Length == 0)))
            {
                return default;
            }

            var meshDesc = new RhiMeshPipelineDesc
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
                AmplificationEntryPoint = pass.AmplificationEntryPoint ?? string.Empty,
                MeshEntryPoint = pass.MeshEntryPoint,
                PixelEntryPoint = pass.PixelEntryPoint,
                DebugName = $"{asset.Name}_{key.Pass}_{key.Permutation.Features:X}"
            };

            CreatedCount++;
            return _device.CreateMeshPipeline(meshDesc);
        }

        var vsKey = new ShaderVariantKey(key.ShaderId, key.Pass, ShaderStage.Vertex, key.Permutation);
        byte[] vsBytes = useCache ? _shaderCache.GetOrCompile(in vsKey) : _shaderCache.CompileFresh(in vsKey);

        bool hasPixel = !string.IsNullOrEmpty(pass.PixelEntryPoint)
            && (key.Pass != ShaderPassId.ShadowCaster || (key.Permutation.FeatureFlags & ShaderFeatureFlags.AlphaTest) != 0);

        byte[] psBytes = Array.Empty<byte>();
        string psEntry = string.Empty;
        if (hasPixel)
        {
            var psKey = new ShaderVariantKey(key.ShaderId, key.Pass, ShaderStage.Pixel, key.Permutation);
            psBytes = useCache ? _shaderCache.GetOrCompile(in psKey) : _shaderCache.CompileFresh(in psKey);
            psEntry = pass.PixelEntryPoint;
        }
        if (_shaderCache.IsVerificationMode && (vsBytes.Length == 0 || (hasPixel && psBytes.Length == 0)))
        {
            return default;
        }

        var desc = new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = vsBytes,
            PixelShaderBytecode = psBytes,
            VertexLayout = StandardVertexLayout,
            VertexStrideBytes = (uint)Unsafe.SizeOf<AibouVertex>(),
            ColorTargetFormats = colorFormats,
            DepthTargetFormat = depthFormat,
            CullMode = key.State.CullMode,
            BlendMode = key.State.BlendMode,
            DepthMode = key.State.DepthMode,
            Stencil = key.State.ToStencilDesc(),
            ColorWriteEnabled = key.State.ColorWriteEnabled,
            Topology = key.State.Topology,
            BindingModel = RhiBindingModel.Main,
            VertexEntryPoint = pass.VertexEntryPoint,
            PixelEntryPoint = psEntry,
            DebugName = $"{asset.Name}_{key.Pass}_{key.Permutation.Features:X}"
        };

        CreatedCount++;
        return _device.CreateGraphicsPipeline(desc);
    }

    private static (RhiFormat[] ColorFormats, RhiFormat DepthFormat) ResolveTargetFormats(byte targetLayoutId) => targetLayoutId switch
    {
        TargetLayoutForwardMain => (ForwardMainFormats, RhiFormat.D24_UNorm_S8_UInt),
        TargetLayoutTransparent => (TransparentFormats, RhiFormat.D24_UNorm_S8_UInt),
        TargetLayoutShadowCaster => (Array.Empty<RhiFormat>(), RhiFormat.D32_Float),
        TargetLayoutRsmCaster => (RsmFormats, RhiFormat.D32_Float),
        TargetLayoutOutline => (ForwardMainFormats, RhiFormat.D24_UNorm_S8_UInt),
        TargetLayoutDepthPrePass => (DepthPrePassFormats, RhiFormat.D24_UNorm_S8_UInt),
        _ => (ForwardMainFormats, RhiFormat.D24_UNorm_S8_UInt)
    };
}
