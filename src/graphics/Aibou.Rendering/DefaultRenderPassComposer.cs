using System.Diagnostics.CodeAnalysis;
using Aibou.Rendering.Passes;
using Aibou.Rendering.PostProcess;
using Aibou.Rendering.RenderGraph;
using Aibou.RHI;
using static Aibou.Rendering.RendererPassPlan;

namespace Aibou.Rendering;

internal static class DefaultRenderPassComposer
{
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "Pass ownership transfers to the returned recipe, which disposes untransferred passes or transfers them to the render graph.")]
    internal static RenderPassComposition Compose(
        RendererSubsystem renderer,
        RendererOptions options,
        IRHIDevice device)
    {
        var recipe = new RenderPassRecipe();
        RayTracingSceneCache? rayTracingScene = null;
        var capabilities = renderer.EffectiveCapabilities;
        var tier = new RendererShaderTier(
            "runtime",
            capabilities.MeshShaderTier > 0,
            capabilities.SupportsRayTracing && device is IRHIRayTracingCapability,
            capabilities.ShaderModelMajor > 6 ||
                capabilities.ShaderModelMajor == 6 && capabilities.ShaderModelMinor >= 6,
            capabilities.BindlessTier > 0);
        RendererPassPlan plan = RendererPassPlan.Create(options, tier, renderer.Compiler is not null, capabilities.ShaderTarget);
        renderer.PackReflectionRoughness = plan.Contains(RendererPassFlags.HybridReflections);
        if (renderer.DynamicLightingRuntimePath ==
            Aibou.Rendering.Dynamic.DynamicLightingRuntimePath.RasterLightingFallback)
        {
            System.Diagnostics.Trace.TraceWarning(
                "[Aibou.Rendering] Dynamic lighting was requested, but GPU transport is unavailable; " +
                "using standard raster lighting without dynamic GI or ray-traced reflections.");
        }

        try
        {
            if (plan.Contains(RendererPassFlags.SkinCache))
            {
                renderer.CreateSkinCache();
                if (renderer.SkinCache?.IsEnabled == true)
                {
                    recipe.Add(new SkinCachePass());
                }
            }

            if (plan.Contains(RendererPassFlags.Sky))
            {
                recipe.Add(new SkyIblBakePass());
            }

            if (plan.Contains(RendererPassFlags.ShadowMap))
            {
                recipe.Add(new ShadowMapPass(options.ShadowMapSize));
            }
            if (plan.Contains(RendererPassFlags.LocalShadow))
            {
                recipe.Add(new LocalShadowPass(options, renderer.Scene));
            }

            if (plan.Contains(RendererPassFlags.ClusterLightCull))
            {
                recipe.Add(new ClusterLightCullPass(options));
            }
            if (plan.Contains(RendererPassFlags.ProbeGi))
            {
                recipe.Add(new ReflectiveShadowMapPass(options.RsmSize));
                recipe.Add(new ProbeGiUpdatePass(renderer));
            }
            if (plan.Contains(RendererPassFlags.HairShadow))
            {
                recipe.Add(new HairShadowPass());
            }

            if (plan.Contains(RendererPassFlags.DepthPrePass))
            {
                recipe.Add(new DepthPrePass());
            }

            bool rayTracingEnabled =
                plan.Contains(RendererPassFlags.RayTracedShadows) ||
                plan.Contains(RendererPassFlags.RayTracedReflections | RendererPassFlags.HybridReflectionRays);
            if (plan.Contains(RendererPassFlags.MainGeometry))
            {
                recipe.Add(new MainGeometryPass(options, enableHdrUav: rayTracingEnabled ||
                    plan.Contains(RendererPassFlags.DynamicLighting | RendererPassFlags.Atmosphere | RendererPassFlags.HybridReflections)));
            }
            if (plan.Contains(RendererPassFlags.DeferredLighting))
            {
                // Consume opaque material G-buffer data before outline, AO, and indirect-composite passes.
                recipe.Add(new DeferredLightingPass());
            }
            if (plan.Contains(RendererPassFlags.Outline))
            {
                recipe.Add(new OutlinePass());
            }
            if (plan.Contains(RendererPassFlags.Ssao))
            {
                recipe.Add(new AmbientOcclusionPass());
                recipe.Add(new AoBlurPass());
            }
            if (plan.Contains(RendererPassFlags.IndirectComposite))
            {
                recipe.Add(new IndirectCompositePass(options));
            }
            if (rayTracingEnabled && device is IRHIRayTracingCapability rayTracing)
            {
                rayTracingScene = new RayTracingSceneCache(rayTracing, options.MaxSceneInstances);
                if (plan.Contains(RendererPassFlags.RayTracedShadows))
                {
                    recipe.Add(new RayTracedShadowsPass(options));
                }

                if (plan.Contains(RendererPassFlags.RayTracedReflections))
                {
                    recipe.Add(new RayTracedReflectionsPass(options));
                }
            }
            if (plan.Contains(RendererPassFlags.DynamicLighting))
            {
                recipe.Add(new DynamicLightingPass());
            }
            if (plan.Contains(RendererPassFlags.HybridReflections))
            {
                recipe.Add(new HybridReflectionTracePass(options, plan.Contains(RendererPassFlags.HybridReflectionRays)));
                recipe.Add(new HybridReflectionResolvePass());
            }
            if (plan.Contains(RendererPassFlags.EdgeOutline))
            {
                recipe.Add(new EdgeOutlinePass());
            }
            if (plan.Contains(RendererPassFlags.TransparentForward))
            {
                recipe.Add(new TransparentForwardPass(options));
            }
            if (options.MsaaSampleCount > 1)
            {
                recipe.Add(new MsaaResolvePass());
            }
            if (plan.Contains(RendererPassFlags.Atmosphere))
            {
                recipe.Add(new AtmospherePass());
            }
            if (plan.Contains(RendererPassFlags.Ssr))
            {
                recipe.Add(new SsrPass());
            }

            if (plan.Contains(RendererPassFlags.Taa))
            {
                var extension = options.ReconstructionExtension;
                IRenderPass reconstructionPass = extension is not null && extension.IsSupported(device)
                    ? extension.CreatePass(options) ??
                        throw new InvalidOperationException("A supported reconstruction extension returned no render pass.")
                    : new TaaPass();
                recipe.Add(reconstructionPass);
            }

            if (plan.Contains(RendererPassFlags.DepthOfField))
            {
                recipe.Add(new DepthOfFieldPass());
            }

            if (plan.Contains(RendererPassFlags.MotionBlur))
            {
                recipe.Add(new MotionBlurPass());
            }

            if (plan.Contains(RendererPassFlags.Bloom))
            {
                recipe.Add(new BloomPass());
            }

            if (plan.Contains(RendererPassFlags.RetroPost))
            {
                recipe.Add(new RetroPostPass(renderer.Scene));
                recipe.Add(new RetroFeedbackHistoryPass(renderer.Scene));
            }
            if (plan.Contains(RendererPassFlags.CustomPostProcessing))
            {
                recipe.Add(new CustomPostProcessPass(options, renderer.Scene,
                    PostProcessStage.BeforeTemporal, RHIFormat.R16G16B16A16_Float));
                recipe.Add(new CustomPostProcessPass(options, renderer.Scene,
                    PostProcessStage.BeforeTonemapping, RHIFormat.R16G16B16A16_Float));
            }
            if (plan.Contains(RendererPassFlags.PostProcess))
            {
                recipe.Add(new PostProcessPass(options, device.BackBufferFormat, renderer.Scene));
                recipe.Add(new CustomPostProcessPass(options, renderer.Scene,
                    PostProcessStage.AfterTonemapping, device.BackBufferFormat));
            }
            if (plan.Contains(RendererPassFlags.Fxaa))
            {
                recipe.Add(new FxaaPass(options, device.BackBufferFormat));
            }
            if (plan.Contains(RendererPassFlags.Smaa))
            {
                recipe.Add(new SmaaEdgePass(options));
                recipe.Add(new SmaaBlendWeightsPass(options));
                recipe.Add(new SmaaPass(options, device.BackBufferFormat));
            }

            if (plan.Contains(RendererPassFlags.IntegerUpscale))
            {
                recipe.Add(new IntegerUpscalePass(device, "PostTarget",
                    options.RenderWidth, options.RenderHeight, renderer.Compiler,
                    stage: RenderPassStage.PostProcess, order: 10));
            }
            options.ApplyDefault3DRecipe(recipe);
            return new RenderPassComposition(recipe, rayTracingScene);
        }
        catch
        {
            recipe.Dispose();
            rayTracingScene?.Dispose();
            throw;
        }
    }
}
