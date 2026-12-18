using Aibou.Rhi;
using Aibou.Rhi.Shaders.Graph;
using Aibou.Shaders;
using Aibou.Shaders.Generated;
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
        string source = SelectSource(target,
            ResolveHlsl(BuiltInShaders.UiOverlayHlslPath, BuiltInShaders.UiOverlayHlsl, overrides, fallback),
            BuiltInShaders.UiOverlayWgsl);
        return Pair("AibouUiVS", "AibouUiPS", source, "UiVS", "UiPS");
    }

    /// <summary>Returns the vertex and pixel requests used by <see cref="Aibou.Rendering.Passes.SpriteBatchPass"/>.</summary>
    public static IReadOnlyList<ShaderCompileRequest> SpriteBatch(
        RhiShaderTarget target,
        IShaderSourceProvider? overrides = null,
        IShaderSourceProvider? fallback = null)
    {
        string source = SelectSource(target,
            ResolveHlsl(BuiltInShaders.SpriteBatchHlslPath, BuiltInShaders.SpriteBatchHlsl, overrides, fallback),
            BuiltInShaders.SpriteBatchWgsl);
        return Pair("AibouSpriteVS", "AibouSpritePS", source, "SpriteVS", "SpritePS");
    }

    /// <summary>Returns the pixel request used for unsigned-index sprite batches.</summary>
    public static ShaderCompileRequest SpriteBatchUInt(RhiShaderTarget target)
    {
        var sources = new GeneratedShaderSourceProvider();
        if (!sources.TryReadSource("Hlsl/Passes/SpriteBatchUInt.hlsl", out string source))
        {
            throw new InvalidOperationException("The generated unsigned-index sprite shader is missing.");
        }

        return new ShaderCompileRequest(
            "AibouSpriteUIntPS",
            target.IsWgsl ? global::Aibou.Rendering.Shaders.BuiltIn.SpriteBatchUIntShader.Wgsl : source,
            "SpriteUIntPS",
            ShaderStage.Pixel);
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
                : BuiltInShaders.CreateSources(graphEmitter);
            string lighting = SelectSource(target, BuiltInShaders.LightingHlsl, BuiltInShaders.LightingWgsl);
            Add(requests, "AibouLightingVS", lighting, "LightingVS", ShaderStage.Vertex);
            Add(requests, "AibouSkyPS", lighting, "SkyPS", ShaderStage.Pixel);
            Add(requests, "AibouCompositePS", lighting, "CompositePS", ShaderStage.Pixel);

            string mainHlsl = ResolveHlsl("Hlsl/Passes/ForwardMain.hlsl", builtIn.MainSceneHlsl, overrides, fallback);
            Add(requests, "AibouMainVS", SelectSource(target, mainHlsl, builtIn.MainSceneWgsl), "MainVS", ShaderStage.Vertex);
            Add(requests, "AibouMainPS", SelectSource(target, mainHlsl, builtIn.MainSceneWgsl), "MainPS", ShaderStage.Pixel);

            string shadowHlsl = ResolveHlsl("Hlsl/Passes/ShadowCaster.hlsl", mainHlsl, overrides, fallback);
            Add(requests, "AibouShadowVS", SelectSource(target, shadowHlsl, builtIn.ShadowCasterWgsl), "ShadowVS", ShaderStage.Vertex);
            if (plan.Contains(RendererPassFlags.ProbeGi))
            {
                Add(requests, "AibouRsmVS", SelectSource(target, mainHlsl, builtIn.RsmCasterWgsl), "RsmVS", ShaderStage.Vertex);
                Add(requests, "AibouRsmPS", SelectSource(target, mainHlsl, builtIn.RsmCasterWgsl), "RsmPS", ShaderStage.Pixel);
                Add(requests, "AibouGiUpdatePS", lighting, "GiUpdatePS", ShaderStage.Pixel);
            }

            if (plan.Contains(RendererPassFlags.ClusterLightCull))
            {
                Add(requests, "AibouClusterBuildCS", global::Aibou.Rendering.Shaders.Passes.ClusterBuildShader.Hlsl,
                    "ClusterBuildCS", ShaderStage.Compute);
                Add(requests, "AibouClusterCullCS", global::Aibou.Rendering.Shaders.Passes.ClusterCullShader.Hlsl,
                    "ClusterCullCS", ShaderStage.Compute);
            }
            if (plan.Contains(RendererPassFlags.SkinCache) &&
                global::Aibou.Rendering.Shaders.Passes.SkinCacheComputeShader.Module.TryGetArtifact(
                    target.IsWgsl ? ShaderLanguage.Wgsl : ShaderLanguage.Hlsl,
                    out GeneratedShaderArtifact? skinCacheArtifact))
            {
                Add(requests, "AibouSkinCacheCS", skinCacheArtifact.Source, "SkinCacheCS", ShaderStage.Compute);
            }

            string post = SelectSource(target, BuiltInShaders.PostProcessHlsl, BuiltInShaders.PostProcessWgsl);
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
                Add(requests, "AibouRayTracedShadowsCS",
                    SelectSource(target, RayTracedShadowsShader.Hlsl, RayTracedShadowsShader.Wgsl),
                    "RayTracedShadowsCS", ShaderStage.Compute);
            }
            if (plan.Contains(RendererPassFlags.RayTracedReflections))
            {
                Add(requests, "AibouRayTracedReflectionsCS",
                    SelectSource(target, RayTracedReflectionsShader.Hlsl, RayTracedReflectionsShader.Wgsl),
                    "RayTracedReflectionsCS", ShaderStage.Compute);
            }
            if (plan.Contains(RendererPassFlags.Ssr))
            {
                AddPair(requests, target, "AibouSsrVS", "AibouSsrPS",
                    SsrShader.Hlsl, SsrShader.Wgsl, "SsrVS", "SsrPS");
            }
            if (plan.Contains(RendererPassFlags.Taa))
            {
                AddPair(requests, target, "AibouTaaVS", "AibouTaaPS",
                    TaaShader.Hlsl, TaaShader.Wgsl, "TaaVS", "TaaPS");
            }
            if (plan.Contains(RendererPassFlags.DepthOfField))
            {
                AddPair(requests, target, "AibouDofVS", "AibouDofPS",
                    DepthOfFieldShader.Hlsl, DepthOfFieldShader.Wgsl, "DofVS", "DofPS");
            }
            if (plan.Contains(RendererPassFlags.MotionBlur))
            {
                AddPair(requests, target, "AibouMotionBlurVS", "AibouMotionBlurPS",
                    MotionBlurShader.Hlsl, MotionBlurShader.Wgsl, "MotionBlurVS", "MotionBlurPS");
            }
            if (plan.Contains(RendererPassFlags.Bloom))
            {
                AddPair(requests, target, "AibouBloomVS", "AibouBloomPS",
                    global::Aibou.Rendering.Shaders.BuiltIn.BloomShader.Hlsl,
                    global::Aibou.Rendering.Shaders.BuiltIn.BloomShader.Wgsl,
                    "BloomVS", "BloomPS");
            }
            if (plan.Contains(RendererPassFlags.RetroPost))
            {
                AddPair(requests, target, "AibouRetroPostVS", "AibouRetroPostPS",
                    global::Aibou.Rendering.Shaders.BuiltIn.RetroPostShader.Hlsl,
                    global::Aibou.Rendering.Shaders.BuiltIn.RetroPostShader.Wgsl,
                    "RetroVS", "RetroPS");
            }
            if (plan.Contains(RendererPassFlags.Fxaa))
            {
                AddPair(requests, target, "AibouFxaaVS", "AibouFxaaPS",
                    global::Aibou.Rendering.Shaders.BuiltIn.FxaaShader.Hlsl,
                    global::Aibou.Rendering.Shaders.BuiltIn.FxaaShader.Wgsl,
                    "FxaaVS", "FxaaPS");
            }
            if (plan.Contains(RendererPassFlags.IntegerUpscale))
            {
                AddPair(requests, target, "AibouIntegerUpscaleVS", "AibouIntegerUpscalePS",
                    BuiltInShaders.IntegerUpscaleHlsl, BuiltInShaders.IntegerUpscaleWgsl,
                    "UpscaleVS", "UpscalePS");
            }
            AddPair(requests, target, "EdgeOutlineVS", "EdgeOutlinePS",
                global::Aibou.Rendering.Shaders.Passes.EdgeOutlineShader.Hlsl,
                global::Aibou.Rendering.Shaders.Passes.EdgeOutlineShader.Wgsl,
                "EdgeOutlineVS", "EdgeOutlinePS");
            return Array.AsReadOnly(requests
                .DistinctBy(static request => (request.Name, request.Stage, request.EntryPoint, request.Source))
                .OrderBy(static request => request.Name, StringComparer.Ordinal)
                .ThenBy(static request => request.Stage)
                .ToArray());
    }

    private static IReadOnlyList<ShaderCompileRequest> Pair(
        string vertexName,
        string pixelName,
        string source,
        string vertexEntry,
        string pixelEntry) =>
    [
        new ShaderCompileRequest(vertexName, source, vertexEntry, ShaderStage.Vertex),
        new ShaderCompileRequest(pixelName, source, pixelEntry, ShaderStage.Pixel)
    ];

    private static string ResolveHlsl(
        string path,
        string embedded,
        IShaderSourceProvider? overrides,
        IShaderSourceProvider? fallback)
    {
        if (overrides is not null && overrides.TryReadSource(path, out string overrideSource))
        {
            return overrideSource;
        }
        if (fallback is not null && fallback.TryReadSource(path, out string fallbackSource))
        {
            return fallbackSource;
        }

        return embedded;
    }

    private static string SelectSource(RhiShaderTarget target, string hlsl, string wgsl) =>
        target.IsWgsl ? wgsl : hlsl;

    private static void Add(
        List<ShaderCompileRequest> requests,
        string name,
        string source,
        string entryPoint,
        ShaderStage stage) =>
        requests.Add(new ShaderCompileRequest(name, source, entryPoint, stage));

    private static void AddPair(
        List<ShaderCompileRequest> requests,
        RhiShaderTarget target,
        string vertexName,
        string pixelName,
        string hlsl,
        string wgsl,
        string vertexEntry,
        string pixelEntry)
    {
        string source = SelectSource(target, hlsl, wgsl);
        Add(requests, vertexName, source, vertexEntry, ShaderStage.Vertex);
        Add(requests, pixelName, source, pixelEntry, ShaderStage.Pixel);
    }
}
