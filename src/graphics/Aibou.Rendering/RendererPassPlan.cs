using Aibou.Rendering.Shaders;
using Aibou.RHI;

namespace Aibou.Rendering;

internal sealed class RendererPassPlan
{
    [Flags]
    internal enum RendererPassFlags : ulong
    {
        None = 0,
        SkinCache = 1UL << 0,
        Sky = 1UL << 1,
        ShadowMap = 1UL << 2,
        LocalShadow = 1UL << 3,
        ClusterLightCull = 1UL << 4,
        ProbeGi = 1UL << 5,
        HairShadow = 1UL << 6,
        DepthPrePass = 1UL << 7,
        MainGeometry = 1UL << 8,
        Outline = 1UL << 9,
        Ssao = 1UL << 10,
        AoBlur = 1UL << 11,
        IndirectComposite = 1UL << 12,
        RayTracedShadows = 1UL << 13,
        RayTracedReflections = 1UL << 14,
        EdgeOutline = 1UL << 15,
        TransparentForward = 1UL << 16,
        Ssr = 1UL << 17,
        Taa = 1UL << 18,
        DepthOfField = 1UL << 19,
        MotionBlur = 1UL << 20,
        Bloom = 1UL << 21,
        RetroPost = 1UL << 22,
        RetroFeedbackHistory = 1UL << 23,
        CustomPostProcessing = 1UL << 24,
        PostProcess = 1UL << 25,
        Fxaa = 1UL << 26,
        IntegerUpscale = 1UL << 27,
        DynamicLighting = 1UL << 28,
        Atmosphere = 1UL << 29,
        Smaa = 1UL << 30,
        HybridReflections = 1UL << 31,
        HybridReflectionRays = 1UL << 32,
        GBuffer = 1UL << 33,
        DeferredLighting = 1UL << 34
    }

    private RendererPassPlan(
        RendererPassFlags flags,
        IReadOnlyList<RendererShaderPassRequirement> materialPasses)
    {
        Flags = flags;
        MaterialPasses = materialPasses;
    }

    public RendererPassFlags Flags { get; }
    public IReadOnlyList<RendererShaderPassRequirement> MaterialPasses { get; }
    public bool Contains(RendererPassFlags flag) => (Flags & flag) != 0;

    public static RendererPassPlan Create(
        RendererOptions options,
        RendererShaderTier tier,
        bool compilerAvailable,
        RHIShaderTarget target)
    {
        if (!options.UseDefault3DPasses)
        {
            return new(RendererPassFlags.None, Array.Empty<RendererShaderPassRequirement>());
        }

        RendererPassFlags flags = options.MsaaSampleCount > 1
            ? RendererPassFlags.ShadowMap |
                RendererPassFlags.MainGeometry |
                RendererPassFlags.TransparentForward |
                RendererPassFlags.CustomPostProcessing |
                RendererPassFlags.PostProcess
            : RendererPassFlags.ShadowMap |
                RendererPassFlags.MainGeometry |
                RendererPassFlags.Outline |
                RendererPassFlags.IndirectComposite |
                RendererPassFlags.EdgeOutline |
                RendererPassFlags.TransparentForward |
                RendererPassFlags.CustomPostProcessing |
                RendererPassFlags.PostProcess;
        if (options.Strategy == RenderStrategy.Deferred)
        {
            if (!target.IsHlsl || options.MsaaSampleCount != 1)
            {
                throw new NotSupportedException(
                    "Deferred lighting requires a single-sample HLSL target with the seven-target G-buffer layout.");
            }
            flags |= RendererPassFlags.GBuffer | RendererPassFlags.DeferredLighting;
        }
        if (options.EnableClusteredLighting && target.IsHlsl)
        {
            flags |= RendererPassFlags.ClusterLightCull;
        }
        if (options.EnableDynamicLighting && tier.ShaderModel66 && tier.BindlessResources &&
            compilerAvailable && target.IsHlsl)
        {
            flags |= RendererPassFlags.DynamicLighting;
        }
        if (options.EnableAtmosphere && target.IsHlsl)
        {
            flags |= RendererPassFlags.Atmosphere;
        }
        if (options.EnableComputeSkinCache && compilerAvailable)
        {
            flags |= RendererPassFlags.SkinCache;
        }
        if (options.EnableSky)
        {
            flags |= RendererPassFlags.Sky;
        }
        if (options.MaxShadowedSpotLights > 0 || options.MaxShadowedPointLights > 0 || options.MaxShadowedAreaLights > 0)
        {
            flags |= RendererPassFlags.LocalShadow;
        }
        if (options.EnableProbeGi)
        {
            flags |= RendererPassFlags.ProbeGi;
        }
        if (options.EnableHairShadow)
        {
            flags |= RendererPassFlags.HairShadow;
        }
        if (options.EnableDepthPrePass)
        {
            flags |= RendererPassFlags.DepthPrePass;
        }
        if (options.EnableSsao)
        {
            flags |= RendererPassFlags.Ssao | RendererPassFlags.AoBlur;
        }
        if (tier.RayTracing && (options.EnableRayTracedShadows || options.EnableRayTracedReflections))
        {
            if (options.EnableRayTracedShadows)
            {
                flags |= RendererPassFlags.RayTracedShadows;
            }
            if (options.EnableRayTracedReflections && !options.EnableHybridReflections)
            {
                flags |= RendererPassFlags.RayTracedReflections;
            }
        }
        if (options.EnableHybridReflections && tier.ShaderModel66 && tier.BindlessResources &&
            compilerAvailable && target.IsHlsl)
        {
            flags |= RendererPassFlags.HybridReflections;
            if (tier.RayTracing && options.HybridReflectionRayQueries)
            {
                flags |= RendererPassFlags.HybridReflectionRays;
            }
        }
        else if (options.EnableSsr || options.EnableHybridReflections)
        {
            flags |= RendererPassFlags.Ssr;
        }
        if (options.EnableTaa)
        {
            flags |= RendererPassFlags.Taa;
        }
        if (options.EnableDepthOfField)
        {
            flags |= RendererPassFlags.DepthOfField;
        }
        if (options.EnableMotionBlur)
        {
            flags |= RendererPassFlags.MotionBlur;
        }
        if (options.EnableBloom)
        {
            flags |= RendererPassFlags.Bloom;
        }
        if (options.EnableRetroPost)
        {
            flags |= RendererPassFlags.RetroPost | RendererPassFlags.RetroFeedbackHistory;
        }
        if (options.UseFxaaPass)
        {
            flags |= RendererPassFlags.Fxaa;
        }
        if (options.UseSmaaPass)
        {
            flags |= RendererPassFlags.Smaa;
        }
        if (options.UseInternalResolution && !options.UseTemporalUpscaling)
        {
            flags |= RendererPassFlags.IntegerUpscale;
        }

        List<RendererShaderPassRequirement> passes =
        [
            new(ShaderPassId.ForwardMain, options.Strategy == RenderStrategy.Deferred
                ? PipelineVariantCache.TargetLayoutGBuffer : PipelineVariantCache.TargetLayoutForwardMain, RHIBlendMode.Opaque),
            new(ShaderPassId.Transparent, PipelineVariantCache.TargetLayoutTransparent, RHIBlendMode.AlphaBlend),
            new(ShaderPassId.Transparent, PipelineVariantCache.TargetLayoutTransparent, RHIBlendMode.Additive),
            new(ShaderPassId.ShadowCaster, PipelineVariantCache.TargetLayoutShadowCaster)
        ];
        if (options.MsaaSampleCount == 1)
        {
            passes.Add(new(ShaderPassId.Outline, PipelineVariantCache.TargetLayoutOutline));
        }
        if ((flags & RendererPassFlags.DepthPrePass) != 0)
        {
            passes.Add(new(ShaderPassId.DepthPrePass, PipelineVariantCache.TargetLayoutDepthPrePass));
        }
        if ((flags & RendererPassFlags.ProbeGi) != 0)
        {
            passes.Add(new(ShaderPassId.RsmCaster, PipelineVariantCache.TargetLayoutRsmCaster));
        }
        if (tier.MeshShaders && tier.ShaderModel66 && options.MsaaSampleCount == 1)
        {
            passes.Add(new(ShaderPassId.MeshletForward, PipelineVariantCache.TargetLayoutForwardMain, RHIBlendMode.Opaque));
        }

        return new(flags, Array.AsReadOnly(passes.ToArray()));
    }
}
