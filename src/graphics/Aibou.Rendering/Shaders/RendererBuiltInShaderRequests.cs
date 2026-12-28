using Aibou.RHI;
using Aibou.RHI.Shaders.Graph;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.Rendering.Shaders.Passes;
using static Aibou.Rendering.RendererPassPlan;

namespace Aibou.Rendering.Shaders;

/// <summary>Creates the exact direct compiler requests used by renderer-owned built-in passes.</summary>
public static class RendererBuiltInShaderRequests
{
    /// <summary>Returns the vertex and pixel requests used by <see cref="Aibou.Rendering.Passes.SpriteBatchPass"/>.</summary>
    public static IReadOnlyList<ShaderCompileRequest> SpriteBatch(
        RHIShaderTarget target,
        IShaderSourceProvider? overrides = null,
        IShaderSourceProvider? fallback = null)
    {
        return Pair(
            BuiltIn.SpriteBatchShader.Module,
            BuiltIn.SpriteBatchShader.Entries.SpriteVS,
            BuiltIn.SpriteBatchShader.Entries.SpritePS,
            target,
            "AibouSprite",
            overrides,
            fallback);
    }

    /// <summary>Returns the pixel request used for unsigned-index sprite batches.</summary>
    public static ShaderCompileRequest SpriteBatchUInt(RHIShaderTarget target)
    {
        return BuiltIn.SpriteBatchUIntShader.Module.CreateShaderCompileRequest(
            target, BuiltIn.SpriteBatchUIntShader.Entries.SpriteUIntPS, "AibouSpriteUIntPS");
    }

    /// <summary>Returns compiler requests for the built-in shaders selected by renderer options and capabilities.</summary>
    public static IReadOnlyList<ShaderCompileRequest> ForRenderer(
        RendererOptions options,
        RendererShaderTier tier,
        RHIShaderTarget target,
        IShaderSourceProvider? overrides = null,
        IShaderSourceProvider? fallback = null,
        IShaderGraphEmitter? graphEmitter = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(tier.Name);

        List<ShaderCompileRequest> requests = [];
        requests.AddRange(SpriteBatch(target, overrides, fallback));
        requests.Add(SpriteBatchUInt(target));
        foreach (IRendererFeature feature in options.Features)
        {
            feature.CollectShaderRequests(target, requests);
        }
        if (options.EnableRayQueries && tier.RayTracing && tier.ShaderModel66 && target.IsHlsl)
        {
            requests.Add(HardwareRayQueryShader.Module.CreateShaderCompileRequest(
                target, HardwareRayQueryShader.Entries.HardwareRayQueryCS, "AibouHardwareRayQueryCS"));
        }
        if (options.EnablePathTracing && tier.RayTracing && tier.ShaderModel66 &&
            tier.BindlessResources && target.IsHlsl)
        {
            requests.Add(CreatePathTraceRequest(target, "AibouPathTraceCS", rayQueries: true));
        }
        RendererPassPlan plan = RendererPassPlan.Create(options, tier, compilerAvailable: true, target);
        if (!plan.Contains(RendererPassFlags.MainGeometry))
        {
            return Array.AsReadOnly(requests.ToArray());
        }

        // Scene, shadow and RSM stages are material variants, not standalone programs.
        AddLightingProgram(BuiltInShaders.LightingPrograms.Sky);
        AddLightingProgram(BuiltInShaders.LightingPrograms.Composite);

        if (plan.Contains(RendererPassFlags.ProbeGi))
        {
            AddLightingProgram(BuiltInShaders.LightingPrograms.GiUpdate);
        }

        if (plan.Contains(RendererPassFlags.DeferredLighting))
        {
            requests.AddRange(DeferredLighting(target));
            requests.AddRange(DeferredLighting(target, simplePoints: true));
        }
        if (plan.Contains(RendererPassFlags.ClusterLightCull))
        {
            requests.Add(ClusterBuildShader.Module.CreateShaderCompileRequest(
                target, ClusterBuildShader.Entries.ClusterBuildCS, "AibouClusterBuildCS"));
            requests.Add(ClusterCullShader.Module.CreateShaderCompileRequest(
                target, ClusterCullShader.Entries.ClusterCullCS, "AibouClusterCullCS"));
        }
        if (plan.Contains(RendererPassFlags.SkinCache))
        {
            requests.Add(SkinCacheComputeShader.Module.CreateShaderCompileRequest(
                target, SkinCacheComputeShader.Entries.SkinCacheCS, "AibouSkinCacheCS"));
        }
        if (options.EnableDepthPrePass && tier.ShaderModel66 && target.IsHlsl)
        {
            requests.Add(SceneVisibilityShader.Module.CreateShaderCompileRequest(
                target, SceneVisibilityShader.Entries.BuildHiZCS, "AibouSceneHiZ"));
            requests.Add(SceneVisibilityShader.Module.CreateShaderCompileRequest(
                target, SceneVisibilityShader.Entries.CullDrawsCS, "AibouSceneCull"));
        }

        requests.AddRange(PostProcess(target, overrides, fallback));
        if (plan.Contains(RendererPassFlags.Sky))
        {
            AddLightingProgram(BuiltInShaders.LightingPrograms.IblBake);
        }
        if (plan.Contains(RendererPassFlags.Ssao))
        {
            AddLightingProgram(BuiltInShaders.LightingPrograms.Gtao);
            AddLightingProgram(BuiltInShaders.LightingPrograms.AoBlur);
        }
        if (plan.Contains(RendererPassFlags.RayTracedShadows))
        {
            requests.Add(RayTracedShadowsShader.Module.CreateShaderCompileRequest(
                target, RayTracedShadowsShader.Entries.RayTracedShadowsCS, "AibouRayTracedShadowsCS"));
        }
        if (plan.Contains(RendererPassFlags.RayTracedReflections))
        {
            requests.Add(RayTracedReflectionsShader.Module.CreateShaderCompileRequest(
                target, RayTracedReflectionsShader.Entries.RayTracedReflectionsCS, "AibouRayTracedReflectionsCS"));
        }
        if (plan.Contains(RendererPassFlags.HybridReflections))
        {
            requests.Add(HybridReflectionTraceShader.Module.CreateShaderCompileRequest(
                target, HybridReflectionTraceShader.Entries.ReflectionTraceCS, "AibouReflectionTraceCS",
                ReflectionDefines(plan.Contains(RendererPassFlags.HybridReflectionRays))));
            requests.Add(HybridReflectionResolveShader.Module.CreateShaderCompileRequest(
                target, HybridReflectionResolveShader.Entries.ReflectionResolveCS, "AibouReflectionResolveCS"));
        }
        if (plan.Contains(RendererPassFlags.DynamicLighting))
        {
            requests.Add(CreatePathTraceRequest(
                target, "AibouDynamicTransportCS", rayQueries: tier.RayTracing, hybrid: options.HybridLighting is not null));
            requests.Add(RadianceCacheResolveShader.Module.CreateShaderCompileRequest(
                target, RadianceCacheResolveShader.Entries.RadianceCacheResolveCS, "AibouRadianceCacheResolveCS"));
            requests.Add(options.HybridLighting is not null
                ? HybridGiResolveShader.Module.CreateShaderCompileRequest(
                    target, HybridGiResolveShader.Entries.HybridGiResolveCS, "AibouHybridGiResolveCS")
                : GiDenoiseShader.Module.CreateShaderCompileRequest(
                    target, GiDenoiseShader.Entries.GiDenoiseCS, "AibouGiDenoiseCS"));
        }
        if (plan.Contains(RendererPassFlags.Atmosphere))
        {
            requests.Add(AtmosphereShader.Module.CreateShaderCompileRequest(
                target, AtmosphereShader.Entries.AtmosphereCS, "AibouAtmosphereCS"));
        }
        foreach (var effect in Effects)
        {
            if (plan.Contains(effect.Flag))
            {
                requests.AddRange(Pair(
                    effect.Module, effect.Vertex, effect.Pixel, target, effect.Name, overrides, fallback));
            }
        }
        return Array.AsReadOnly(requests
            .DistinctBy(static request => (request.Name, request.Stage, request.EntryPoint, request.Source))
            .OrderBy(static request => request.Name, StringComparer.Ordinal)
            .ThenBy(static request => request.Stage)
            .ToArray());

        void AddLightingProgram(ShaderProgramReference program) =>
            requests.AddRange(BuiltInShaders.Lighting.CreateGraphicsProgramRequests(
                target, program, "AibouLighting", overrides: overrides, fallback: fallback));
    }

    private static readonly (
        RendererPassFlags Flag,
        GeneratedShaderModule Module,
        ShaderEntryReference Vertex,
        ShaderEntryReference Pixel,
        string Name)[] Effects =
    [
        (RendererPassFlags.Ssr, SsrShader.Module, SsrShader.Entries.SsrVS, SsrShader.Entries.SsrPS, "AibouSsr"),
        (RendererPassFlags.Taa, TaaShader.Module, TaaShader.Entries.TaaVS, TaaShader.Entries.TaaPS, "AibouTaa"),
        (RendererPassFlags.DepthOfField, DepthOfFieldShader.Module,
            DepthOfFieldShader.Entries.DofVS, DepthOfFieldShader.Entries.DofPS, "AibouDof"),
        (RendererPassFlags.MotionBlur, MotionBlurShader.Module,
            MotionBlurShader.Entries.MotionBlurVS, MotionBlurShader.Entries.MotionBlurPS, "AibouMotionBlur"),
        (RendererPassFlags.Bloom, BuiltIn.BloomShader.Module,
            BuiltIn.BloomShader.Entries.BloomVS, BuiltIn.BloomShader.Entries.BloomPS, "AibouBloom"),
        (RendererPassFlags.RetroPost, BuiltIn.RetroPostShader.Module,
            BuiltIn.RetroPostShader.Entries.RetroVS, BuiltIn.RetroPostShader.Entries.RetroPS, "AibouRetroPost"),
        (RendererPassFlags.Fxaa, BuiltIn.FxaaShader.Module,
            BuiltIn.FxaaShader.Entries.FxaaVS, BuiltIn.FxaaShader.Entries.FxaaPS, "AibouFxaa"),
        (RendererPassFlags.Smaa, BuiltIn.SmaaEdgeShader.Module,
            BuiltIn.SmaaEdgeShader.Entries.EdgeVS, BuiltIn.SmaaEdgeShader.Entries.EdgePS, "AibouSmaaEdge"),
        (RendererPassFlags.Smaa, BuiltIn.SmaaBlendWeightShader.Module,
            BuiltIn.SmaaBlendWeightShader.Entries.BlendVS, BuiltIn.SmaaBlendWeightShader.Entries.BlendPS,
            "AibouSmaaBlendWeights"),
        (RendererPassFlags.Smaa, BuiltIn.SmaaNeighborhoodShader.Module,
            BuiltIn.SmaaNeighborhoodShader.Entries.NeighborhoodVS,
            BuiltIn.SmaaNeighborhoodShader.Entries.NeighborhoodPS, "AibouSmaaNeighborhood"),
        (RendererPassFlags.IntegerUpscale, BuiltIn.IntegerUpscaleShader.Module,
            BuiltIn.IntegerUpscaleShader.Entries.UpscaleVS, BuiltIn.IntegerUpscaleShader.Entries.UpscalePS,
            "AibouIntegerUpscale"),
        (RendererPassFlags.EdgeOutline, EdgeOutlineShader.Module,
            EdgeOutlineShader.Entries.EdgeOutlineVS, EdgeOutlineShader.Entries.EdgeOutlinePS, "EdgeOutline")
    ];

    internal static (ShaderCompileResult Vertex, ShaderCompileResult Pixel) CompileEffect(
        RendererPassFlags flag,
        RHIShaderTarget target,
        IShaderCompiler compiler,
        IShaderSourceProvider? overrides = null)
    {
        foreach (var effect in Effects)
        {
            if (effect.Flag == flag)
            {
                var requests = Pair(effect.Module, effect.Vertex, effect.Pixel, target, effect.Name, overrides, null);
                return (compiler.Compile(requests[0]), compiler.Compile(requests[1]));
            }
        }

        throw new ArgumentOutOfRangeException(nameof(flag));
    }

    internal static (ShaderCompileResult Vertex, ShaderCompileResult Pixel) CompileSmaaEdges(
        RHIShaderTarget target,
        IShaderCompiler compiler,
        IShaderSourceProvider? overrides = null) =>
        CompilePair(BuiltIn.SmaaEdgeShader.Module, BuiltIn.SmaaEdgeShader.Entries.EdgeVS,
            BuiltIn.SmaaEdgeShader.Entries.EdgePS, target, compiler, "AibouSmaaEdge", overrides);

    internal static (ShaderCompileResult Vertex, ShaderCompileResult Pixel) CompileSmaaBlendWeights(
        RHIShaderTarget target,
        IShaderCompiler compiler,
        IShaderSourceProvider? overrides = null) =>
        CompilePair(BuiltIn.SmaaBlendWeightShader.Module, BuiltIn.SmaaBlendWeightShader.Entries.BlendVS,
            BuiltIn.SmaaBlendWeightShader.Entries.BlendPS, target, compiler, "AibouSmaaBlendWeights", overrides);

    internal static (ShaderCompileResult Vertex, ShaderCompileResult Pixel) CompileSmaaNeighborhood(
        RHIShaderTarget target,
        IShaderCompiler compiler,
        IShaderSourceProvider? overrides = null) =>
        CompilePair(BuiltIn.SmaaNeighborhoodShader.Module, BuiltIn.SmaaNeighborhoodShader.Entries.NeighborhoodVS,
            BuiltIn.SmaaNeighborhoodShader.Entries.NeighborhoodPS, target, compiler, "AibouSmaaNeighborhood", overrides);

    private static (ShaderCompileResult Vertex, ShaderCompileResult Pixel) CompilePair(
        GeneratedShaderModule module,
        ShaderEntryReference vertex,
        ShaderEntryReference pixel,
        RHIShaderTarget target,
        IShaderCompiler compiler,
        string name,
        IShaderSourceProvider? overrides)
    {
        ShaderCompileRequest[] requests = Pair(module, vertex, pixel, target, name, overrides, null);
        return (compiler.Compile(requests[0]), compiler.Compile(requests[1]));
    }

    internal static ShaderCompileRequest[] PostProcess(
        RHIShaderTarget target, IShaderSourceProvider? overrides, IShaderSourceProvider? fallback = null)
    {
        var pair = Pair(
            BuiltIn.PostProcessShader.Module,
            BuiltIn.PostProcessShader.Entries.PostVS,
            BuiltIn.PostProcessShader.Entries.PostPS,
            target,
            "AibouPost",
            overrides,
            fallback);
        var module = BuiltIn.PostProcessShader.Module;
        var standard = module.CreateShaderCompileRequest(target, BuiltIn.PostProcessShader.Entries.StandardPostPS, "AibouStandardPostPS");
        return [.. pair, GeneratedShaderModuleCompilation.ApplySourceProviders(module, target, standard, overrides, fallback)];
    }

    internal static IReadOnlyDictionary<string, string> ReflectionDefines(bool rays) =>
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [rays ? "AIBOU_RAY_QUERY" : "AIBOU_SCREEN_ONLY"] = "1"
        };

    private static ShaderCompileRequest CreatePathTraceRequest(
        RHIShaderTarget target,
        string name,
        bool rayQueries,
        bool hybrid = false)
    {
        string define = rayQueries ? "AIBOU_RAY_QUERY" : "AIBOU_COMPUTE_TRAVERSAL";
        return (hybrid ? WavefrontShader.Module : PathTraceShader.Module).CreateShaderCompileRequest(
            target,
            hybrid ? WavefrontShader.Entries.WavefrontCS : PathTraceShader.Entries.PathTraceCS,
            name,
            new Dictionary<string, string>(StringComparer.Ordinal) { [define] = "1" });
    }

    internal static ShaderCompileRequest[] DeferredLighting(RHIShaderTarget target) =>
        DeferredLighting(target, simplePoints: false);

    internal static ShaderCompileRequest[] DeferredLighting(RHIShaderTarget target, bool simplePoints)
    {
        IReadOnlyDictionary<string, string>? defines = simplePoints
            ? new Dictionary<string, string>(StringComparer.Ordinal) { ["AIBOU_SIMPLE_POINTS"] = "1" }
            : null;
        string name = simplePoints ? "AibouDeferredSimplePoints" : "AibouDeferred";
        var module = BuiltIn.DeferredLightingShader.Module;
        var vs = module.CreateShaderCompileRequest(target,
            BuiltIn.DeferredLightingShader.Entries.DeferredVS, name + "VS", defines);
        var ps = module.CreateShaderCompileRequest(target,
            BuiltIn.DeferredLightingShader.Entries.DeferredPS, name + "PS", defines);
        return [
            GeneratedShaderModuleCompilation.ApplySourceProviders(module, target, vs, null, null),
            GeneratedShaderModuleCompilation.ApplySourceProviders(module, target, ps, null, null)
        ];
    }

    internal static ShaderCompileRequest[] Pair(
        GeneratedShaderModule module,
        ShaderEntryReference vertex,
        ShaderEntryReference pixel,
        RHIShaderTarget target,
        string name,
        IShaderSourceProvider? overrides,
        IShaderSourceProvider? fallback)
    {
        var vs = module.CreateShaderCompileRequest(target, vertex, name + "VS");
        var ps = module.CreateShaderCompileRequest(target, pixel, name + "PS");
        return [
            GeneratedShaderModuleCompilation.ApplySourceProviders(module, target, vs, overrides, fallback),
            GeneratedShaderModuleCompilation.ApplySourceProviders(module, target, ps, overrides, fallback)
        ];
    }
}
