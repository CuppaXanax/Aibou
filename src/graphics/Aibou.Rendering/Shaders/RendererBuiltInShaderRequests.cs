using Aibou.Rhi;
using Aibou.Rhi.Shaders.Graph;
using Aibou.Shaders;
using Aibou.Rendering.Shaders.Passes;
using static Aibou.Rendering.RendererPassPlan;

namespace Aibou.Rendering.Shaders;

/// <summary>Creates the exact direct compiler requests used by renderer-owned built-in passes.</summary>
public static class RendererBuiltInShaderRequests
{
    /// <summary>Returns the vertex and pixel requests used by <see cref="Aibou.Rendering.Passes.UiOverlayPass"/>.</summary>
    public static IReadOnlyList<ShaderCompileRequest> UiOverlay(
        RhiShaderTarget target,
        IShaderSourceProvider? overrides = null,
        IShaderSourceProvider? fallback = null)
    {
        return Pair(BuiltIn.UiOverlayShader.Module, target, "AibouUi", "Ui", overrides, fallback);
    }

    /// <summary>Returns the vertex and pixel requests used by <see cref="Aibou.Rendering.Passes.SpriteBatchPass"/>.</summary>
    public static IReadOnlyList<ShaderCompileRequest> SpriteBatch(
        RhiShaderTarget target,
        IShaderSourceProvider? overrides = null,
        IShaderSourceProvider? fallback = null)
    {
        return Pair(BuiltIn.SpriteBatchShader.Module, target, "AibouSprite", "Sprite", overrides, fallback);
    }

    /// <summary>Returns the pixel request used for unsigned-index sprite batches.</summary>
    public static ShaderCompileRequest SpriteBatchUInt(RhiShaderTarget target)
    {
        return BuiltIn.SpriteBatchUIntShader.Module.CreateShaderCompileRequest(target, "SpriteUIntPS", "AibouSpriteUIntPS");
    }

    /// <summary>Returns compiler requests for the built-in shaders selected by renderer options and capabilities.</summary>
    public static IReadOnlyList<ShaderCompileRequest> ForRenderer(
        RendererOptions options,
        RendererShaderTier tier,
        RhiShaderTarget target,
        IShaderSourceProvider? overrides = null,
        IShaderSourceProvider? fallback = null,
        IShaderGraphEmitter? graphEmitter = null)
    {
            ArgumentNullException.ThrowIfNull(options);
            ArgumentException.ThrowIfNullOrWhiteSpace(tier.Name);

            List<ShaderCompileRequest> requests = [];
            requests.AddRange(UiOverlay(target, overrides, fallback));
            requests.AddRange(SpriteBatch(target, overrides, fallback));
            requests.Add(SpriteBatchUInt(target));
            RendererPassPlan plan = RendererPassPlan.Create(options, tier, compilerAvailable: true, target);
            if (!plan.Contains(RendererPassFlags.MainGeometry))
            {
                return Array.AsReadOnly(requests.ToArray());
            }

            BuiltInShaderSources builtIn = graphEmitter is null
                ? throw new ArgumentNullException(nameof(graphEmitter),
                    "A graph emitter is required to enumerate the standard renderer's generated scene shader requests.")
                : new BuiltInShaderSources(graphEmitter, overrides, fallback);
            string lighting = BuiltInShaders.ResolveSource(BuiltInShaders.LightingLogicalPath, target,
                BuiltInShaders.LightingHlsl, BuiltInShaders.LightingWgsl, overrides, fallback);
            Add(requests, "AibouLightingVS", lighting, "LightingVS", ShaderStage.Vertex);
            Add(requests, "AibouSkyPS", lighting, "SkyPS", ShaderStage.Pixel);
            Add(requests, "AibouCompositePS", lighting, "CompositePS", ShaderStage.Pixel);

            string main = builtIn.MainScene;
            Add(requests, "AibouMainVS", main, "MainVS", ShaderStage.Vertex);
            Add(requests, "AibouMainPS", main, "MainPS", ShaderStage.Pixel);

            string shadow = builtIn.ShadowCaster;
            Add(requests, "AibouShadowVS", shadow, "ShadowVS", ShaderStage.Vertex);
            if (plan.Contains(RendererPassFlags.ProbeGi))
            {
                string rsm = builtIn.RsmCaster;
                Add(requests, "AibouRsmVS", rsm, "RsmVS", ShaderStage.Vertex);
                Add(requests, "AibouRsmPS", rsm, "RsmPS", ShaderStage.Pixel);
                Add(requests, "AibouGiUpdatePS", lighting, "GiUpdatePS", ShaderStage.Pixel);
            }

            if (plan.Contains(RendererPassFlags.ClusterLightCull))
            {
                requests.Add(ClusterBuildShader.Module.CreateShaderCompileRequest(target, "ClusterBuildCS", "AibouClusterBuildCS"));
                requests.Add(ClusterCullShader.Module.CreateShaderCompileRequest(target, "ClusterCullCS", "AibouClusterCullCS"));
            }
            if (plan.Contains(RendererPassFlags.SkinCache))
            {
                requests.Add(SkinCacheComputeShader.Module.CreateShaderCompileRequest(target, "SkinCacheCS", "AibouSkinCacheCS"));
            }

            string post = BuiltInShaders.ResolveSource(BuiltInShaders.PostProcessLogicalPath, target,
                BuiltInShaders.PostProcessHlsl, BuiltInShaders.PostProcessWgsl, overrides, fallback);
            Add(requests, "AibouPostVS", post, "PostVS", ShaderStage.Vertex);
            Add(requests, "AibouPostPS", post, "PostPS", ShaderStage.Pixel);
            if (plan.Contains(RendererPassFlags.Sky))
            {
                Add(requests, "AibouIblBakePS", lighting, "IblBakePS", ShaderStage.Pixel);
            }
            if (plan.Contains(RendererPassFlags.Ssao))
            {
                Add(requests, "AibouGtaoPS", lighting, "GtaoPS", ShaderStage.Pixel);
                Add(requests, "AibouAoBlurPS", lighting, "AoBlurPS", ShaderStage.Pixel);
            }
            if (plan.Contains(RendererPassFlags.RayTracedShadows))
            {
                requests.Add(RayTracedShadowsShader.Module.CreateShaderCompileRequest(target, "RayTracedShadowsCS", "AibouRayTracedShadowsCS"));
            }
            if (plan.Contains(RendererPassFlags.RayTracedReflections))
            {
                requests.Add(RayTracedReflectionsShader.Module.CreateShaderCompileRequest(target, "RayTracedReflectionsCS", "AibouRayTracedReflectionsCS"));
            }
            foreach (var effect in Effects)
            {
                if (plan.Contains(effect.Flag))
                {
                    requests.AddRange(Pair(effect.Module, target, effect.Name, effect.Entry, overrides, fallback));
                }
            }
            return Array.AsReadOnly(requests
                .DistinctBy(static request => (request.Name, request.Stage, request.EntryPoint, request.Source))
                .OrderBy(static request => request.Name, StringComparer.Ordinal)
                .ThenBy(static request => request.Stage)
                .ToArray());
    }

    private static readonly (RendererPassFlags Flag, GeneratedShaderModule Module, string Name, string Entry)[] Effects =
    [
        (RendererPassFlags.Ssr, SsrShader.Module, "AibouSsr", "Ssr"),
        (RendererPassFlags.Taa, TaaShader.Module, "AibouTaa", "Taa"),
        (RendererPassFlags.DepthOfField, DepthOfFieldShader.Module, "AibouDof", "Dof"),
        (RendererPassFlags.MotionBlur, MotionBlurShader.Module, "AibouMotionBlur", "MotionBlur"),
        (RendererPassFlags.Bloom, BuiltIn.BloomShader.Module, "AibouBloom", "Bloom"),
        (RendererPassFlags.RetroPost, BuiltIn.RetroPostShader.Module, "AibouRetroPost", "Retro"),
        (RendererPassFlags.Fxaa, BuiltIn.FxaaShader.Module, "AibouFxaa", "Fxaa"),
        (RendererPassFlags.IntegerUpscale, BuiltIn.IntegerUpscaleShader.Module, "AibouIntegerUpscale", "Upscale"),
        (RendererPassFlags.EdgeOutline, EdgeOutlineShader.Module, "EdgeOutline", "EdgeOutline")
    ];

    internal static (ShaderCompileResult Vertex, ShaderCompileResult Pixel) CompileEffect(
        RendererPassFlags flag, RendererSubsystem renderer, IShaderCompiler compiler)
    {
        foreach (var effect in Effects)
        {
            if (effect.Flag == flag)
            {
                var requests = Pair(effect.Module, renderer.RhiDevice.ShaderTarget, effect.Name, effect.Entry,
                    renderer.ShaderLibrary?.SourceProvider, null);
                return (compiler.Compile(requests[0]), compiler.Compile(requests[1]));
            }
        }
        throw new ArgumentOutOfRangeException(nameof(flag));
    }

    private static ShaderCompileRequest[] Pair(GeneratedShaderModule module, RhiShaderTarget target,
        string name, string entry, IShaderSourceProvider? overrides, IShaderSourceProvider? fallback)
    {
        var vs = module.CreateShaderCompileRequest(target, entry + "VS", name + "VS");
        var ps = module.CreateShaderCompileRequest(target, entry + "PS", name + "PS");
        string path = module.GetArtifact(target.IsWgsl ? ShaderLanguage.Wgsl : ShaderLanguage.Hlsl)!.LogicalPath;
        if ((overrides != null && overrides.TryReadSource(path, out string source)) ||
            (fallback != null && fallback.TryReadSource(path, out source)))
        {
            vs = vs with { Source = source };
            ps = ps with { Source = source };
        }
        return [vs, ps];
    }

    private static void Add(
        List<ShaderCompileRequest> requests,
        string name,
        string source,
        string entryPoint,
        ShaderStage stage) =>
        requests.Add(new ShaderCompileRequest(name, source, entryPoint, stage));

}
