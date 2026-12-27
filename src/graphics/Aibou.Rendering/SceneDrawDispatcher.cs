using Aibou.Core.Deformation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Rendering.Dispatch;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.VirtualGeometry;
using Aibou.Rhi;

namespace Aibou.Rendering;

/// <summary>
/// Thin internal coordinator wiring <see cref="FrameObjectUploader"/>, <see cref="DrawBatchEncoder"/>,
/// <see cref="GeometryPassDispatcher"/>, and <see cref="ShadowPassDispatcher"/> for <see cref="RendererSubsystem"/>.
/// </summary>
internal sealed class SceneDrawDispatcher : ISceneDrawList, IDisposable
{
    private const int MainRenderTargetCount = 4;
    private int _activeTargetCount;
    private readonly RendererSubsystem _renderer;
    private readonly FrameObjectUploader _frameUploader;
    private readonly DrawBatchEncoder _encoder;
    private readonly GeometryPassDispatcher _geometry;
    private readonly ShadowPassDispatcher _shadows;
    private readonly VirtualGeometrySceneDraw _virtualGeometry;

    private bool _useCustomMainOverride;
    private MainGeometryPass? _mainPass;
    private ShadowMapPass? _shadowPass;
    private ReflectiveShadowMapPass? _rsmPass;
    private readonly RhiTextureHandle[] _activeMainTargets = new RhiTextureHandle[PipelineVariantCache.GBufferFormats.Length];
    private RhiTextureHandle _activeMainDepth;

    internal bool ClusteredLightingReady
    {
        get => _frameUploader.ClusteredLightingReady;
        set => _frameUploader.ClusteredLightingReady = value;
    }

    internal RhiBufferHandle LightingConstantBuffer => _frameUploader.LightingConstantBuffer;
    internal FrameObjectUploader FrameUploader => _frameUploader;
    internal ulong LightingConstantBufferOffset => _frameUploader.LightingConstantBufferOffset;
    internal RhiBufferHandle CurrentLocalLightsBuffer => _frameUploader.CurrentLocalLightsBuffer;
    internal RhiBufferHandle ClusterAabbsBuffer => _frameUploader.ClusterAabbsBuffer;
    internal RhiBufferHandle LightGridBuffer => _frameUploader.LightGridBuffer;
    internal RhiBufferHandle ClusterLightIndexBuffer => _frameUploader.ClusterLightIndexBuffer;
    internal int VirtualGeometryUploadedBytesLastFrame => _virtualGeometry.UploadedBytesLastFrame;
    internal int GpuHiZDispatchesLastFrame => _geometry.GpuHiZDispatchesLastFrame;
    internal int GpuIndirectDrawsLastFrame => _geometry.GpuIndirectDrawsLastFrame;
    internal int GpuVisibleObjectsLastFrame => _geometry.GpuVisibleObjectsLastFrame;
    internal int GpuVisibilityCandidatesLastFrame => _geometry.GpuVisibilityCandidatesLastFrame;
    internal void CompleteGpuVisibilityReadback(int slot) => _geometry.CompleteGpuVisibilityReadback(slot);
    internal void FinalizeGpuVisibilityReadback(IRhiCommandList cmd) => _geometry.FinalizeGpuVisibilityReadback(cmd);

    private RhiPipelineHandle MainOverridePipeline => _mainPass?.MainPipeline ?? RhiPipelineHandle.Invalid;
    private RhiPipelineHandle MainOverrideStencilPipeline => _mainPass?.MainStencilPipeline ?? RhiPipelineHandle.Invalid;
    private RhiPipelineHandle ShadowOverridePipeline => _shadowPass?.ShadowPipeline ?? RhiPipelineHandle.Invalid;
    private RhiPipelineHandle RsmOverridePipeline => _rsmPass?.RsmPipeline ?? RhiPipelineHandle.Invalid;

    internal SceneDrawDispatcher(
        RendererSubsystem renderer,
        IRhiDevice device,
        RendererOptions options,
        RenderScene scene,
        IContentManager? content,
        IDeformationProvider? deformationProvider,
        GpuResourceUploader uploader,
        BonePaletteAllocator bones,
        int maxDrawsPerFrame)
    {
        _renderer = renderer;
        _frameUploader = new FrameObjectUploader(renderer, device, options, scene, content, deformationProvider, bones);
        _encoder = new DrawBatchEncoder(renderer, device, content, deformationProvider, uploader, bones,
            maxDrawsPerFrame, options.MeshFirstUse);
        _virtualGeometry = new VirtualGeometrySceneDraw(renderer, device, content, deformationProvider, _frameUploader, _encoder);
        _geometry = new GeometryPassDispatcher(renderer, options, content, _frameUploader, _encoder);
        _shadows = new ShadowPassDispatcher(renderer, device, content, _frameUploader, _encoder, _virtualGeometry);
    }

    internal void AttachPass(IRenderPass pass)
    {
        switch (pass)
        {
            case MainGeometryPass main:
                _mainPass = main;
                break;
            case ShadowMapPass shadow:
                _shadowPass = shadow;
                break;
            case ReflectiveShadowMapPass rsm:
                _rsmPass = rsm;
                break;
        }
    }

    internal void Initialize()
    {
        _frameUploader.Initialize();
        _geometry.Initialize();
    }

    internal void BeginFrame(int slot)
    {
        _frameUploader.BeginFrame(slot);
        _encoder.BeginFrame();
        _geometry.BeginFrame(slot);
    }

    internal void BuildSceneDepthPyramid(
        IRhiCommandList cmd, RhiTextureHandle depth, uint width, uint height, RenderScene scene) =>
        _geometry.BuildSceneDepthPyramid(cmd, depth, width, height, scene, _useCustomMainOverride);

    internal bool ShouldPrepareGpuVisibility => _geometry.ShouldPrepareGpuVisibility;
    internal void BeginVisibilityPreparation() => _geometry.BeginVisibilityPreparation();
    internal void ExecuteDeferredVisibilityDraws(RenderGraphContext ctx, in RenderView view, uint viewBit)
    {
        _geometry.ExecuteDeferredVisibilityDraws(ctx, viewBit);
        _virtualGeometry.DrawView(ctx, in view, viewBit, shadowOnly: false);
    }

    internal void CompleteDeferredVisibilityDraws() => _geometry.CompleteDeferredVisibilityDraws();

    internal void SetViewIndex(int viewIndex) => _frameUploader.SetViewIndex(viewIndex);

    internal void UploadClusterLightingBuffers() => _frameUploader.UploadClusterLightingBuffers();
    internal void UploadLightingConstants() => _frameUploader.UploadLightingConstants();
    internal void PrepareFrameObjects(RenderScene scene) => _frameUploader.PrepareFrameObjects(scene);
    internal void PrepareVirtualGeometryFrame(RenderScene scene, ulong frameIndex) =>
        _virtualGeometry.BeginFrame(scene, frameIndex);

    internal bool HasTransparentDrawsInScene(RenderScene scene) => _geometry.HasTransparentDrawsInScene(scene);
    internal bool HasVisibleEyesThroughHairOverlay(RenderScene scene) => _geometry.HasVisibleEyesThroughHairOverlay(scene);
    internal bool HasHairShadowCasters(RenderScene scene) => _geometry.HasHairShadowCasters(scene);
    internal bool HasOutlines(RenderScene scene) => _geometry.HasOutlines(scene);

    internal void SetMainRenderTargets(
        IRhiCommandList cmd,
        RhiTextureHandle hdrColor,
        RhiTextureHandle motionVectors,
        RhiTextureHandle indirectColor,
        RhiTextureHandle normalDepth,
        RhiTextureHandle depth,
        ReadOnlySpan<RhiTextureHandle> materialTargets)
    {
        _activeMainTargets[0] = hdrColor;
        _activeMainTargets[1] = motionVectors;
        _activeMainTargets[2] = indirectColor;
        _activeMainTargets[3] = normalDepth;
        _activeMainDepth = depth;
        materialTargets.CopyTo(_activeMainTargets.AsSpan(MainRenderTargetCount));
        _activeTargetCount = MainRenderTargetCount + materialTargets.Length;
        RebindMainRenderTargets(cmd);
    }

    internal void RebindMainRenderTargets(IRhiCommandList cmd) =>
        cmd.SetRenderTargets(_activeMainTargets.AsSpan(0, _activeTargetCount), _activeMainDepth);

    internal void SetTransparentRenderTargets(IRhiCommandList cmd, RhiTextureHandle hdrColor, RhiTextureHandle depth) =>
        _encoder.SetTransparentRenderTargets(cmd, hdrColor, depth);

    internal RhiTextureHandle EnsureBakedLightmapTexture(Baking.BakedLightmap? lightmap) =>
        _frameUploader.EnsureBakedLightmapTexture(lightmap);

    internal void BindMainLightingResources(
        IRhiCommandList cmd,
        RhiTextureHandle shadow,
        RhiTextureHandle ibl,
        RhiTextureHandle gi,
        RhiTextureHandle sceneDepthCopy = default,
        RhiTextureHandle hairShadowMask = default,
        RhiTextureHandle sceneDepthNoHair = default,
        RhiTextureHandle localShadowAtlas = default,
        RhiTextureHandle bakedLightmap = default) =>
        _frameUploader.BindMainLightingResources(cmd, shadow, ibl, gi, sceneDepthCopy, hairShadowMask, sceneDepthNoHair, localShadowAtlas, bakedLightmap);

    internal void BindMainLightingTextures(
        IRhiCommandList cmd,
        RhiTextureHandle shadow,
        RhiTextureHandle ibl,
        RhiTextureHandle gi,
        RhiTextureHandle sceneDepthCopy = default,
        RhiTextureHandle hairShadowMask = default,
        RhiTextureHandle sceneDepthNoHair = default,
        RhiTextureHandle localShadowAtlas = default,
        RhiTextureHandle bakedLightmap = default) =>
        _frameUploader.BindMainLightingTextures(cmd, shadow, ibl, gi, sceneDepthCopy, hairShadowMask, sceneDepthNoHair, localShadowAtlas, bakedLightmap);

    internal bool HasOnlySimplePointLights => _frameUploader.HasOnlySimplePointLights;

    internal void ExecuteSceneDraws(RenderGraphContext ctx, bool shadowOnly)
    {
        var view = RenderView.FromCamera(in ctx.Scene.Camera);
        ExecuteViewDraws(ctx, in view, viewBit: uint.MaxValue, shadowOnly: shadowOnly);
    }

    internal void ExecuteViewDraws(
        RenderGraphContext ctx,
        in RenderView view,
        uint viewBit,
        bool shadowOnly,
        bool depthPrePass = false,
        bool hairShadowOnly = false,
        bool excludeHairDepth = false,
        bool hairOnly = false,
        bool deferDraws = false)
    {
        _geometry.ExecuteViewDraws(
            ctx,
            in view,
            viewBit,
            shadowOnly,
            _useCustomMainOverride,
            MainOverridePipeline,
            MainOverrideStencilPipeline,
            ShadowOverridePipeline,
            depthPrePass,
            hairShadowOnly,
            excludeHairDepth,
            hairOnly,
            deferDraws);
        if (!deferDraws)
        {
            _virtualGeometry.DrawView(ctx, in view, viewBit, shadowOnly, depthPrePass);
        }
    }

    internal void ExecuteOutlineDraws(
        RenderGraphContext ctx,
        RhiTextureHandle hdrColor,
        RhiTextureHandle motionVectors,
        RhiTextureHandle indirectColor,
        RhiTextureHandle normalDepth,
        RhiTextureHandle depth) =>
        _geometry.ExecuteOutlineDraws(ctx, hdrColor, motionVectors, indirectColor, normalDepth, depth);

    internal void ExecuteTransparentDraws(RenderGraphContext ctx, in RenderView view, uint viewBit) =>
        _geometry.ExecuteTransparentDraws(ctx, in view, viewBit);

    internal void ExecuteLocalShadowDraws(
        RenderGraphContext ctx,
        RhiTextureHandle localShadowAtlas,
        RhiTextureHandle previousLocalShadowAtlas,
        uint atlasSize,
        bool cacheEnabled = false) =>
        _shadows.ExecuteLocalShadowDraws(
            ctx, localShadowAtlas, previousLocalShadowAtlas, atlasSize,
            cacheEnabled, _useCustomMainOverride, ShadowOverridePipeline);

    internal void ExecuteShadowCascadeDraws(RenderGraphContext ctx, RhiTextureHandle shadowDepth, uint tileSize) =>
        _shadows.ExecuteShadowCascadeDraws(ctx, shadowDepth, tileSize, _useCustomMainOverride, ShadowOverridePipeline);

    internal void ExecuteRsmDraws(
        RenderGraphContext ctx,
        RhiTextureHandle rsmAlbedo,
        RhiTextureHandle rsmNormal,
        RhiTextureHandle rsmPosition,
        RhiTextureHandle rsmDepth,
        uint size) =>
        _shadows.ExecuteRsmDraws(ctx, rsmAlbedo, rsmNormal, rsmPosition, rsmDepth, size, _useCustomMainOverride, RsmOverridePipeline);

    internal void ConfigureMainOverride(bool enabled)
    {
        _useCustomMainOverride = enabled;
        if (_useCustomMainOverride || _renderer.ShaderLibrary is null)
        {
            return;
        }

        ShaderAsset? std = _renderer.ShaderLibrary.FindByName(ShaderLibrary.StandardTemplateName);
        if (std is null)
        {
            return;
        }

        var defaultState = RenderStateKey.Create(RhiCullMode.None, RhiBlendMode.Opaque, RhiDepthMode.ReadWriteLessEqual);
        ReadOnlySpan<PipelineVariantKey> warmupKeys =
        [
            new PipelineVariantKey(std.Id, ShaderPassId.ForwardMain, PipelineVariantCache.TargetLayoutForwardMain, defaultState, new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Pbr)),
            new PipelineVariantKey(std.Id, ShaderPassId.ShadowCaster, PipelineVariantCache.TargetLayoutShadowCaster, defaultState, new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Pbr))
        ];
        _renderer.ShaderLibrary.Pipelines.Warmup(warmupKeys);
    }

    internal static (uint IndexStart, uint IndexCount) SelectRsmLodRange(AibouMesh mesh) =>
        DrawBatchEncoder.SelectRsmLodRange(mesh);

    internal static bool IntersectsMesh(
        in FrustumPlanes frustum,
        AibouMesh mesh,
        in RenderInstance inst,
        MaterialInstance? material) =>
        DrawBatchEncoder.IntersectsMesh(in frustum, mesh, in inst, material);

    public void DrawView(RenderGraphContext context, in RenderView view, in SceneDrawFilter filter) =>
        ExecuteViewDraws(
            context,
            in view,
            filter.ViewBit,
            filter.ShadowOnly,
            filter.DepthPrePass,
            filter.HairShadowOnly,
            filter.ExcludeHairDepth,
            filter.HairOnly);

    public void DrawTransparent(RenderGraphContext context, in RenderView view, uint viewBit = 1u) =>
        ExecuteTransparentDraws(context, in view, viewBit);

    public void DrawShadowCascades(RenderGraphContext context, RhiTextureHandle shadowDepth, uint tileSize) =>
        ExecuteShadowCascadeDraws(context, shadowDepth, tileSize);

    public void DrawLocalShadows(RenderGraphContext context, RhiTextureHandle localShadowAtlas, uint atlasSize) =>
        ExecuteLocalShadowDraws(context, localShadowAtlas, RhiTextureHandle.Invalid, atlasSize);

    public void Dispose()
    {
        _virtualGeometry.Dispose();
        _geometry.Dispose();
        _frameUploader.Dispose();
    }
}
