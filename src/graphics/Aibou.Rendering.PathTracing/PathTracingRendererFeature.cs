using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.Shaders.Graph;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Rendering;

/// <summary>Enables reference path tracing, dynamic GI, and hardware ray-tracing passes.</summary>
public sealed class PathTracingRendererFeature : IRendererFeature
{
    private readonly RendererOptions _options;
    private readonly IRenderPass[] _passes;
    private RayTracingSceneCache? _rayTracingScene;

    /// <summary>Creates a path-tracing feature for the supplied renderer options.</summary>
    public PathTracingRendererFeature(RendererOptions options, params IRenderPass[] passes)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        ArgumentNullException.ThrowIfNull(passes);
        if (passes.Any(static pass => pass is null))
        {
            throw new ArgumentException("Render passes cannot contain null entries.", nameof(passes));
        }
        _passes = passes.ToArray();
    }

    /// <inheritdoc />
    public string Name => "PathTracing";

    /// <inheritdoc />
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "Pass ownership transfers to the renderer's pass recipe.")]
    public void ConfigurePasses(RendererFeaturePassContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        RendererSubsystem renderer = context.Renderer;
        RendererOptions options = context.Options;
        RHIDeviceCapabilities capabilities = renderer.EffectiveCapabilities;
        RendererShaderTier tier = new(
            "runtime",
            capabilities.MeshShaderTier > 0,
            capabilities.SupportsRayTracing && renderer.RHIDevice is IRHIRayTracingCapability,
            capabilities.ShaderModelMajor > 6 ||
                capabilities.ShaderModelMajor == 6 && capabilities.ShaderModelMinor >= 6,
            capabilities.BindlessTier > 0);
        RendererPassPlan plan = RendererPassPlan.Create(
            options, tier, renderer.Compiler is not null, capabilities.ShaderTarget);

        bool needsRayScene = plan.Contains(RendererPassPlan.RendererPassFlags.RayTracedShadows |
            RendererPassPlan.RendererPassFlags.RayTracedReflections |
            RendererPassPlan.RendererPassFlags.HybridReflectionRays);
        if (needsRayScene && renderer.RHIDevice is IRHIRayTracingCapability rayTracing)
        {
            _rayTracingScene = new RayTracingSceneCache(rayTracing, options.MaxSceneInstances);
            if (plan.Contains(RendererPassPlan.RendererPassFlags.RayTracedShadows))
            {
                context.AddPass(new RayTracedShadowsPass(options, _rayTracingScene));
            }
            if (plan.Contains(RendererPassPlan.RendererPassFlags.RayTracedReflections))
            {
                context.AddPass(new RayTracedReflectionsPass(options, _rayTracingScene));
            }
        }
        else if (options.EnableRayTracedShadows || options.EnableRayTracedReflections)
        {
            TraceRasterFallback();
        }

        if (plan.Contains(RendererPassPlan.RendererPassFlags.DynamicLighting))
        {
            context.AddPass(new DynamicLightingPass());
        }
        else if (options.EnableDynamicLighting)
        {
            TraceRasterFallback();
        }

        if (plan.Contains(RendererPassPlan.RendererPassFlags.HybridReflections))
        {
            bool rays = plan.Contains(RendererPassPlan.RendererPassFlags.HybridReflectionRays);
            context.AddPass(new HybridReflectionTracePass(options, rays, rays ? _rayTracingScene : null));
        }

        foreach (IRenderPass pass in _passes)
        {
            context.AddPass(pass);
        }

        void TraceRasterFallback() =>
            System.Diagnostics.Trace.TraceWarning(
                "[Aibou.Rendering.PathTracing] Requested path-tracing features are unavailable; " +
                "using raster lighting without dynamic GI or ray-traced reflections.");
    }

    /// <inheritdoc />
    public void OnBeforeFrame(RendererSubsystem renderer, RenderScene scene, ulong frameIndex)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(scene);
    }

    /// <inheritdoc />
    public void CollectShaderRequests(RHIShaderTarget target, IList<ShaderCompileRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(requests);
        if (!SupportsPathShaders(target))
        {
            return;
        }

        if (_options.EnablePathTracing)
        {
            Add(PathTraceShader.Module, PathTraceShader.Entries.PathTraceCS, "AibouPathTraceCS",
                new Dictionary<string, string>(StringComparer.Ordinal) { ["AIBOU_RAY_QUERY"] = "1" },
                ShaderCompileRequirements.ShaderModel66 |
                    ShaderCompileRequirements.RayTracing |
                    ShaderCompileRequirements.BindlessResources);
        }
        if (_options.EnableRayTracedShadows)
        {
            Add(RayTracedShadowsShader.Module, RayTracedShadowsShader.Entries.RayTracedShadowsCS,
                "AibouRayTracedShadowsCS", requirements:
                ShaderCompileRequirements.ShaderModel66 | ShaderCompileRequirements.RayTracing);
        }
        if (_options.EnableRayTracedReflections)
        {
            Add(RayTracedReflectionsShader.Module, RayTracedReflectionsShader.Entries.RayTracedReflectionsCS,
                "AibouRayTracedReflectionsCS", requirements:
                ShaderCompileRequirements.ShaderModel66 | ShaderCompileRequirements.RayTracing);
        }
        if (_options.EnableDynamicLighting)
        {
            bool hybrid = _options.HybridLighting is not null;
            GeneratedShaderModule module = hybrid ? WavefrontShader.Module : PathTraceShader.Module;
            ShaderEntryReference entry = hybrid ? WavefrontShader.Entries.WavefrontCS : PathTraceShader.Entries.PathTraceCS;
            Add(module, entry, "AibouDynamicTransportRayQueryCS",
                new Dictionary<string, string>(StringComparer.Ordinal) { ["AIBOU_RAY_QUERY"] = "1" },
                ShaderCompileRequirements.ShaderModel66 |
                    ShaderCompileRequirements.RayTracing |
                    ShaderCompileRequirements.BindlessResources);
            Add(module, entry, "AibouDynamicTransportComputeCS",
                new Dictionary<string, string>(StringComparer.Ordinal) { ["AIBOU_COMPUTE_TRAVERSAL"] = "1" },
                ShaderCompileRequirements.ShaderModel66 | ShaderCompileRequirements.BindlessResources);
            Add(RadianceCacheResolveShader.Module, RadianceCacheResolveShader.Entries.RadianceCacheResolveCS,
                "AibouRadianceCacheResolveCS", requirements:
                ShaderCompileRequirements.ShaderModel66 | ShaderCompileRequirements.BindlessResources);
            Add(GiDenoiseShader.Module, GiDenoiseShader.Entries.GiDenoiseCS, "AibouGiDenoiseCS",
                requirements: ShaderCompileRequirements.ShaderModel66 | ShaderCompileRequirements.BindlessResources);
            if (hybrid)
            {
                Add(HybridGiResolveShader.Module, HybridGiResolveShader.Entries.HybridGiResolveCS,
                    "AibouHybridGiResolveCS", requirements:
                    ShaderCompileRequirements.ShaderModel66 | ShaderCompileRequirements.BindlessResources);
            }
        }
        if (_options.EnableHybridReflections)
        {
            Add(HybridReflectionTraceShader.Module, HybridReflectionTraceShader.Entries.ReflectionTraceCS,
                "AibouReflectionTraceRayQueryCS",
                new Dictionary<string, string>(StringComparer.Ordinal) { ["AIBOU_RAY_QUERY"] = "1" },
                ShaderCompileRequirements.ShaderModel66 | ShaderCompileRequirements.RayTracing);
            Add(HybridReflectionTraceShader.Module, HybridReflectionTraceShader.Entries.ReflectionTraceCS,
                "AibouReflectionTraceScreenCS",
                new Dictionary<string, string>(StringComparer.Ordinal) { ["AIBOU_SCREEN_ONLY"] = "1" },
                ShaderCompileRequirements.ShaderModel66);
        }

        void Add(
            GeneratedShaderModule module,
            ShaderEntryReference entry,
            string name,
            IReadOnlyDictionary<string, string>? defines = null,
            ShaderCompileRequirements requirements = ShaderCompileRequirements.None) =>
            requests.Add(module.CreateShaderCompileRequest(target, entry, name, defines) with
            {
                Requirements = requirements
            });
    }

    /// <summary>Gets ray-scene diagnostics from the most recent traced frame.</summary>
    public RaySceneDiagnostics RaySceneDiagnostics => _rayTracingScene?.Diagnostics ?? default;

    /// <inheritdoc />
    public void Dispose()
    {
        _rayTracingScene?.Dispose();
        _rayTracingScene = null;
    }

    private static bool SupportsPathShaders(RHIShaderTarget target) =>
        target.IsHlsl && Version.TryParse(target.Profile.Replace('_', '.'), out Version? profile) &&
        profile >= new Version(6, 6);
}
