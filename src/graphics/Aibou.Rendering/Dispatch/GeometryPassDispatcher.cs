using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.Materials;
using Aibou.RHI.Shaders.Graph;

namespace Aibou.Rendering.Dispatch;

/// <summary>
/// Dispatches opaque forward/depth/hair views, hull outlines, and back-to-front sorted transparent geometry passes.
/// </summary>
internal sealed class GeometryPassDispatcher : GeometryDispatchContext, IDisposable
{
    private readonly GeometryDrawQueue _queue;
    private readonly OpaqueDispatcher _opaque;
    private readonly OutlineDispatcher _outline;
    private readonly TransparentDispatcher _transparent;

    internal GeometryPassDispatcher(
        RendererSubsystem renderer,
        RendererOptions options,
        IContentManager? content,
        FrameObjectUploader frameUploader,
        DrawBatchEncoder encoder)
        : base(renderer, options, content, frameUploader, encoder)
    {
        _queue = new(renderer, options, content, frameUploader, encoder);
        _opaque = new(renderer, options, content, frameUploader, encoder, _queue);
        _outline = new(renderer, options, content, frameUploader, encoder);
        _transparent = new(renderer, options, content, frameUploader, encoder);
    }

    internal void Initialize() =>
        _queue.Initialize();

    internal void BeginFrame(int slot) =>
        _queue.BeginFrame(slot);

    internal void BeginVisibilityPreparation() =>
        _queue.BeginVisibilityPreparation();

    internal void ExecuteDeferredVisibilityDraws(RenderGraphContext ctx, uint viewBit) =>
        _queue.ExecuteDeferredVisibilityDraws(ctx, viewBit);

    internal void CompleteDeferredVisibilityDraws() =>
        _queue.CompleteDeferredVisibilityDraws();

    internal void BuildSceneDepthPyramid(
        IRHICommandList cmd,
        RHITextureHandle depth,
        uint width,
        uint height,
        RenderScene scene,
        bool useCustomMainOverride) =>
        _queue.BuildSceneDepthPyramid(cmd, depth, width, height, scene, useCustomMainOverride);

    internal int GpuHiZDispatchesLastFrame =>
        _queue.GpuHiZDispatchesLastFrame;

    internal int GpuIndirectDrawsLastFrame =>
        _queue.GpuIndirectDrawsLastFrame;

    internal int GpuVisibleObjectsLastFrame =>
        _queue.GpuVisibleObjectsLastFrame;

    internal int GpuVisibilityCandidatesLastFrame =>
        _queue.GpuVisibilityCandidatesLastFrame;

    internal bool ShouldPrepareGpuVisibility =>
        _queue.ShouldPrepareGpuVisibility;

    internal void CompleteGpuVisibilityReadback(int slot) =>
        _queue.CompleteGpuVisibilityReadback(slot);

    internal void FinalizeGpuVisibilityReadback(IRHICommandList cmd) =>
        _queue.FinalizeGpuVisibilityReadback(cmd);

    public void Dispose() =>
        _queue.Dispose();

    internal void ExecuteViewDraws(
        RenderGraphContext ctx,
        in RenderView view,
        uint viewBit,
        bool shadowOnly,
        bool useCustomMainOverride,
        RHIPipelineHandle mainOverridePipeline,
        RHIPipelineHandle mainOverrideStencilPipeline,
        RHIPipelineHandle shadowOverridePipeline,
        bool depthPrePass = false,
        bool hairShadowOnly = false,
        bool excludeHairDepth = false,
        bool hairOnly = false,
        bool deferDraws = false) =>
        _opaque.ExecuteViewDraws(ctx, view, viewBit, shadowOnly, useCustomMainOverride, mainOverridePipeline, mainOverrideStencilPipeline, shadowOverridePipeline, depthPrePass, hairShadowOnly, excludeHairDepth, hairOnly, deferDraws);

    internal void ExecuteOutlineDraws(
        RenderGraphContext ctx,
        RHITextureHandle hdrColor,
        RHITextureHandle motionVectors,
        RHITextureHandle indirectColor,
        RHITextureHandle normalDepth,
        RHITextureHandle depth) =>
        _outline.ExecuteOutlineDraws(ctx, hdrColor, motionVectors, indirectColor, normalDepth, depth);

    internal void ExecuteTransparentDraws(RenderGraphContext ctx, in RenderView view, uint viewBit) =>
        _transparent.ExecuteTransparentDraws(ctx, view, viewBit);

    internal bool HasTransparentDrawsInScene(RenderScene scene) =>
        _frameUploader.StagedInstanceCount > 0 ? _frameUploader.HasStagedTransparent : HasTransparentDrawsInSceneSlow(scene);

    private bool HasTransparentDrawsInSceneSlow(RenderScene scene)
    {
        if (_content is null || MaterialRegistry is null)
        {
            return false;
        }

        var instances = scene.GetInstancesSpan();
        for (int i = 0; i < instances.Length; i++)
        {
            ref readonly var inst = ref instances[i];
            if (!inst.Active)
            {
                continue;
            }

            if (!_content.TryGetMaterial(inst.Material, out var mat) || mat is null)
            {
                continue;
            }

            var matInst = MaterialRegistry.Resolve(inst.Material, mat);
            if (inst.DrawDomain != default || matInst.RenderState.BlendMode != RHIBlendMode.Opaque)
            {
                return true;
            }
        }
        return false;
    }

    internal bool HasVisibleEyesThroughHairOverlay(RenderScene scene) =>
        _frameUploader.StagedInstanceCount > 0
            ? _frameUploader.HasStagedEyesOverlay
            : HasOptInMaterial(scene, MaterialDrawFlags.EyesThroughHairOverlay, opaqueOnly: false);

    internal bool HasHairShadowCasters(RenderScene scene) =>
        _frameUploader.StagedInstanceCount > 0
            ? _frameUploader.HasStagedHairShadow
            : HasOptInMaterial(scene, MaterialDrawFlags.HairShadowCaster);

    internal bool HasOutlines(RenderScene scene) =>
        _frameUploader.StagedInstanceCount > 0 ? _frameUploader.HasStagedOutline : HasOutlinesSlow(scene);

    private bool HasOutlinesSlow(RenderScene scene)
    {
        if (_content is null || MaterialRegistry is null)
        {
            return false;
        }

        var instances = scene.GetInstancesSpan();
        for (int i = 0; i < instances.Length; i++)
        {
            ref readonly var inst = ref instances[i];
            if (!inst.Active || inst.ViewMask == 0)
            {
                continue;
            }

            if (!_content.TryGetMaterial(inst.Material, out var material) || material is null)
            {
                continue;
            }

            var mat = MaterialRegistry.Resolve(inst.Material, material);
            if (mat.RenderState.BlendMode == RHIBlendMode.Opaque && mat.Params.Npr.W > 0.0001f)
            {
                return true;
            }
        }
        return false;
    }

    private bool HasOptInMaterial(RenderScene scene, MaterialDrawFlags flag, bool opaqueOnly = true)
    {
        if (_content is null || MaterialRegistry is null)
        {
            return false;
        }

        var instances = scene.GetInstancesSpan();
        for (int i = 0; i < instances.Length; i++)
        {
            ref readonly var inst = ref instances[i];
            if (!inst.Active || inst.ViewMask == 0)
            {
                continue;
            }

            if (!_content.TryGetMaterial(inst.Material, out var material) || material is null)
            {
                continue;
            }

            var mat = MaterialRegistry.Resolve(inst.Material, material);
            if ((!opaqueOnly || mat.RenderState.BlendMode == RHIBlendMode.Opaque) &&
                (mat.DrawFlags & (uint)flag) != 0)
            {
                return true;
            }
        }
        return false;
    }
}
