using System.Diagnostics.CodeAnalysis;
using Aibou.Rendering.Passes;
using Aibou.Rendering.PostProcess;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering;

internal static class DefaultRenderPassComposer
{
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "Pass ownership transfers to the returned recipe, which disposes untransferred passes or transfers them to the render graph.")]
    internal static RenderPassComposition Compose(
        RendererSubsystem renderer,
        RendererOptions options,
        IRhiDevice device)
    {
        var recipe = new RenderPassRecipe();
        RayTracingSceneCache? rayTracingScene = null;
        try
        {
            if (options.EnableComputeSkinCache && renderer.Compiler is not null)
            {
                renderer.CreateSkinCache();
                if (renderer.SkinCache?.IsEnabled == true)
                {
                    recipe.Add(new SkinCachePass());
                }
            }

            if (options.EnableSky)
            {
                recipe.Add(new SkyIblBakePass());
            }

            recipe.Add(new ShadowMapPass(options.ShadowMapSize));
            if (options.MaxShadowedSpotLights > 0)
            {
                recipe.Add(new LocalShadowPass(options));
            }

            recipe.Add(new ClusterLightCullPass(options));
            if (options.EnableProbeGi)
            {
                recipe.Add(new ReflectiveShadowMapPass(options.RsmSize));
                recipe.Add(new ProbeGiUpdatePass(renderer));
            }
            if (options.EnableHairShadow)
            {
                recipe.Add(new HairShadowPass(options));
            }

            if (options.EnableDepthPrePass)
            {
                recipe.Add(new DepthPrePass(options));
            }

            bool rayTracingEnabled = (options.EnableRayTracedShadows || options.EnableRayTracedReflections) &&
                device.Capabilities.SupportsRayTracing && device is IRhiRayTracingCapability;
            recipe.Add(new MainGeometryPass(options, enableHdrUav: rayTracingEnabled));
            recipe.Add(new OutlinePass());
            if (options.EnableSsao)
            {
                recipe.Add(new AmbientOcclusionPass(options));
                recipe.Add(new AoBlurPass(options));
            }
            recipe.Add(new IndirectCompositePass(options));
            if ((options.EnableRayTracedShadows || options.EnableRayTracedReflections) &&
                device.Capabilities.SupportsRayTracing && device is IRhiRayTracingCapability rayTracing)
            {
                rayTracingScene = new RayTracingSceneCache(rayTracing, options.MaxSceneInstances);
                if (options.EnableRayTracedShadows)
                {
                    recipe.Add(new RayTracedShadowsPass(options));
                }

                if (options.EnableRayTracedReflections)
                {
                    recipe.Add(new RayTracedReflectionsPass(options));
                }
            }
            recipe.Add(new EdgeOutlinePass());
            recipe.Add(new TransparentForwardPass(options));
            if (options.EnableSsr)
            {
                recipe.Add(new SsrPass(options));
            }

            if (options.EnableTaa)
            {
                recipe.Add(new TaaPass(options));
            }

            if (options.EnableDepthOfField)
            {
                recipe.Add(new DepthOfFieldPass(options));
            }

            if (options.EnableMotionBlur)
            {
                recipe.Add(new MotionBlurPass(options));
            }

            if (options.EnableBloom)
            {
                recipe.Add(new BloomPass(options));
            }

            if (options.EnableRetroPost)
            {
                recipe.Add(new RetroPostPass(options, renderer.Scene));
                recipe.Add(new RetroFeedbackHistoryPass(renderer.Scene));
            }
            recipe.Add(new CustomPostProcessPass(options, renderer.Scene,
                PostProcessStage.BeforeTemporal, RhiFormat.R16G16B16A16_Float));
            recipe.Add(new CustomPostProcessPass(options, renderer.Scene,
                PostProcessStage.BeforeTonemapping, RhiFormat.R16G16B16A16_Float));
            recipe.Add(new PostProcessPass(options, device.BackBufferFormat, renderer.Scene));
            recipe.Add(new CustomPostProcessPass(options, renderer.Scene,
                PostProcessStage.AfterTonemapping, device.BackBufferFormat));
            if (options.UseFxaaPass)
            {
                recipe.Add(new FxaaPass(options, device.BackBufferFormat));
            }

            if (options.UseInternalResolution && !options.UseTemporalUpscaling)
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
