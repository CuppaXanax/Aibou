using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.Materials;
using Aibou.Rhi.Shaders.Graph;

namespace Aibou.Rendering.Dispatch;

internal sealed class OpaqueDispatcher
    : GeometryDispatchContext
{
    internal OpaqueDispatcher(
        RendererSubsystem renderer,
        RendererOptions options,
        IContentManager? content,
        FrameObjectUploader frameUploader,
        DrawBatchEncoder encoder,
        GeometryDrawQueue queue)
        : base(renderer, options, content, frameUploader, encoder)
    {
        _queue = queue;
    }

    private readonly GeometryDrawQueue _queue;

    internal void ExecuteViewDraws(
        RenderGraphContext ctx,
        in RenderView view,
        uint viewBit,
        bool shadowOnly,
        bool useCustomMainOverride,
        RhiPipelineHandle mainOverridePipeline,
        RhiPipelineHandle mainOverrideStencilPipeline,
        RhiPipelineHandle shadowOverridePipeline,
        bool depthPrePass = false,
        bool hairShadowOnly = false,
        bool excludeHairDepth = false,
        bool hairOnly = false,
        bool deferDraws = false)
    {
        var cmd = ctx.CommandList;
        bool useStencil = !shadowOnly && (view.Flags & RenderViewFlags.StencilTestEqual) != 0;
        if (useStencil)
        {
            cmd.SetStencilReference(view.StencilRef);
        }

        if (_content is null)
        {
            return;
        }

        var frameCb = _frameUploader.CurrentFrameCb;
        var lightingCb = _frameUploader.LightingConstantBuffer;
        var objectBuf = _frameUploader.CurrentObjectBuffer;
        var instances = ctx.Scene.GetInstancesSpan();

        uint cullMask = (view.CullMask == 0 ? uint.MaxValue : view.CullMask) & ctx.CullMask;
        Matrix4x4 cullingViewProj = view.UnjitteredViewProj != default ? view.UnjitteredViewProj : view.ViewProj;
        FrustumPlanes frustum = FrustumPlanes.FromViewProjection(in cullingViewProj, view.CullingJitterMarginNdc);
        bool noMotion = (view.Flags & RenderViewFlags.NoMotionVectors) != 0;
        int localLightTotal = shadowOnly ? 0 : _renderer.LightingBuilder.LocalLightCount;
        bool useClustered = !shadowOnly && ShouldUseClusteredForView(ctx, in view);
        int constantCategory = hairShadowOnly ? 4 : shadowOnly ? 1 : depthPrePass ? 2 : 0;
        bool useGpuVisibility = !shadowOnly && !depthPrePass && ShaderLibrary is not null &&
            _queue.ShouldPrepareGpuVisibility &&
            (view.Flags & RenderViewFlags.ObliqueProjection) == 0 &&
            view.ViewProj == ctx.Scene.Camera.ViewProjectionMatrix;
        int pendingVisibilityStart = _queue.BeginView(useGpuVisibility, deferDraws);
        int stableViewSlot = ctx.ViewIndex >= 0
            ? FrameObjectUploader.GetViewConstantSlot(
                ctx.ViewIndex, constantCategory, BitOperations.TrailingZeroCount(viewBit))
            : -1;
        ulong viewCbOffset = _frameUploader.UploadViewConstants(_frameUploader.BuildViewConstants(
            Matrix4x4.Transpose(view.ViewProj),
            Matrix4x4.Transpose(view.PrevViewProj),
            Matrix4x4.Transpose(ctx.Scene.SunLight.LightViewProjection),
            view.Position,
            in ctx.Scene.SunLight,
            new Vector4(localLightTotal, noMotion ? 1f : 0f, (float)ctx.TotalTimeSeconds, useClustered ? 1f : 0f),
            view.Viewport,
            ctx.RenderWidth,
            ctx.RenderHeight), stableViewSlot);
        if (deferDraws)
        {
            _queue.SaveView(viewBit, viewCbOffset);
        }

        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;
        RhiPipelineHandle customOverridePipeline = RhiPipelineHandle.Invalid;
        bool graphicsRootBound = false;

        if (useCustomMainOverride && !depthPrePass)
        {
            customOverridePipeline = shadowOnly ? shadowOverridePipeline : (useStencil ? mainOverrideStencilPipeline : mainOverridePipeline);
            activePipeline = customOverridePipeline;
            cmd.SetPipeline(activePipeline);
            cmd.SetConstantBuffer(1, frameCb, viewCbOffset);
            cmd.SetConstantBuffer(RootSlots.LightingCb, lightingCb, _frameUploader.LightingConstantBufferOffset);
            cmd.SetShaderResourceBuffer(RootSlots.ObjectData, objectBuf);
            graphicsRootBound = true;
        }

        bool hasPendingBatch = false;
        uint batchMeshId = 0;
        uint batchMaterialId = 0;
        RhiPipelineHandle batchPipeline = RhiPipelineHandle.Invalid;
        uint batchIndexStart = 0;
        uint batchIndexCount = 0;
        uint batchStartObjIdx = 0;
        uint batchCount = 0;
        GpuMeshRecord batchGpuMesh = default;
        MaterialInstance? batchMatInst = null;
        bool batchHasStencil = false;
        byte batchStencilRef = 0;
        bool batchSupportsGpuVisibility = false;

        int opaqueCount = _frameUploader.OpaqueStagedCount;
        uint cachedMeshId = 0;
        GpuMeshRecord cachedGpuMesh = default;
        uint cachedPsoMeshId = 0;
        uint cachedPsoMatId = 0;
        ShaderFeatureFlags cachedPsoFlags = (ShaderFeatureFlags)uint.MaxValue;
        RhiPipelineHandle cachedPso = RhiPipelineHandle.Invalid;
        bool cachedPsoHasStencil = false;
        byte cachedPsoStencilRef = 0;
        uint cachedTexMatId = 0;

        for (int s = 0; s < opaqueCount; s++)
        {
            int i = _frameUploader.GetStagedInstanceIndex(s);
            ref var inst = ref instances[i];
            if (!inst.Active)
            {
                continue;
            }

            if (!shadowOnly && ((inst.ViewMask & viewBit) == 0 || (inst.ViewMask & cullMask) == 0))
            {
                continue;
            }

            ref readonly var resolved = ref _frameUploader.GetStagedResolved(i);
            AibouMesh mesh = resolved.Mesh;
            MaterialInstance? matInst = resolved.Material;
            if (matInst is null && _content.TryGetMaterial(inst.Material, out var fallbackMat) && fallbackMat is not null)
            {
                matInst = MaterialRegistry?.Resolve(inst.Material, fallbackMat);
            }

            if (matInst is null && !useCustomMainOverride)
            {
                continue;
            }

            bool useOverrideForDraw = useCustomMainOverride && !depthPrePass &&
                !DrawBatchEncoder.RequiresMaterialSurface(matInst);
            if (useCustomMainOverride && !depthPrePass && !useOverrideForDraw && ShaderLibrary is null)
            {
                continue;
            }

            if (hairShadowOnly && !resolved.CastsHairShadow)
            {
                continue;
            }

            bool isHair = resolved.IsHair;
            if ((excludeHairDepth && isHair) || (hairOnly && !isHair))
            {
                continue;
            }

            if (!resolved.IsOpaque)
            {
                continue;
            }

            bool canUseGpuVisibilityBounds = useGpuVisibility &&
                matInst is not null &&
                matInst.Template.Shader.UsesVisibilityRemapVertexFactory &&
                !useOverrideForDraw &&
                _frameUploader.GetStagedStaticGroup(s) <= 1 &&
                !inst.Deformation.IsValid &&
                mesh.MorphTargets.Length == 0 &&
                !DrawBatchEncoder.RequiresVertexModifier(matInst);
            Vector4 bounds = matInst == resolved.Material
                ? _frameUploader.GetStagedBounds(s)
                : DrawBatchEncoder.ComputeWorldBounds(mesh, in inst, matInst);
            if (!canUseGpuVisibilityBounds && !DrawBatchEncoder.IntersectsBounds(in frustum, bounds))
            {
                continue;
            }

            if (hairShadowOnly && _options.HairShadowMaxDistance > 0f)
            {
                Vector3 center = Vector3.Transform(mesh.Bounds.Center, inst.WorldMatrix);
                float displacementMargin = DrawBatchEncoder.GetExpandedLocalBoundsRadius(mesh, in inst, matInst) -
                    DrawBatchEncoder.GetExpandedLocalBoundsRadius(mesh, in inst, material: null);
                float displacementScale = DrawBatchEncoder.RequiresVertexModifier(matInst)
                    ? DrawBatchEncoder.GetConservativeWorldScale(in inst.WorldMatrix)
                    : DrawBatchEncoder.GetWorldScale(in inst.WorldMatrix);
                float distanceLimit = _options.HairShadowMaxDistance +
                    System.MathF.Max(0f, displacementMargin) * displacementScale;
                if (Vector3.DistanceSquared(view.Position, center) > distanceLimit * distanceLimit)
                {
                    continue;
                }
            }
            if (!shadowOnly && _options.SmallFeatureMinScreenRadiusPx > 0f &&
                GetProjectedSphereRadiusPixels(mesh, in inst, in view, matInst) < _options.SmallFeatureMinScreenRadiusPx)
            {
                continue;
            }

            if (inst.Mesh.Id != cachedMeshId)
            {
                if (!_encoder.TryGetOrUploadMesh(inst.Mesh, mesh, out cachedGpuMesh))
                {
                    continue;
                }

                cachedMeshId = inst.Mesh.Id;
            }
            var gpuMesh = cachedGpuMesh;

            uint indexStart = 0;
            uint indexCount = (uint)mesh.Indices.Length;
            if (mesh.Lods.Length > 0)
            {
                int lodIdx = _frameUploader.GetStagedLod(s);
                var lod = mesh.Lods[lodIdx];
                indexStart = lod.IndexOffset;
                indexCount = lod.IndexCount;
            }

            bool preSkinned = _encoder.TryGetPreSkinnedVertexBuffer(in inst, matInst, out RhiBufferHandle cachedVb, out uint cachedVbOffset);
            uint boneCount = 0;
            ulong boneByteOffset = 0;
            float morph0 = 0f;
            if (!preSkinned && !_encoder.TryResolveDeformation(in inst, out boneCount, out boneByteOffset, out morph0))
            {
                continue;
            }

            uint effectiveMorphTargetCount = preSkinned ? 0u : gpuMesh.MorphTargetCount;
            uint effectiveMorphVertexCount = preSkinned ? 0u : gpuMesh.MorphVertexCount;

            uint objIdx = _frameUploader.GetObjectIndex(i);
            uint activeMorphCount = _frameUploader.GetActiveMorphCount(objIdx);

            RhiTextureHandle boundTex = RhiTextureHandle.Invalid;
            RhiPipelineHandle pipeline = useOverrideForDraw ? customOverridePipeline : activePipeline;
            bool hasStencil = false;
            byte stencilRef = 0;
            if (matInst is not null)
            {
                bool alphaTest = (matInst.Features & ShaderFeatureFlags.AlphaTest) != 0;
                bool hasCoverage = matInst.Template.Shader.HasCoverage;
                if (!shadowOnly || alphaTest || hasCoverage)
                {
                    if (inst.Material.Id != cachedTexMatId)
                    {
                        _encoder.EnsureMaterialTexturesBound(matInst);
                        cachedTexMatId = inst.Material.Id;
                    }
                    boundTex = matInst.BaseColorTexture;
                }

                if (!useOverrideForDraw && ShaderLibrary is not null)
                {
                    ShaderFeatureFlags drawFlags = ShaderFeatureFlags.None;
                    if (boneCount > 0)
                    {
                        drawFlags |= ShaderFeatureFlags.Skinned;
                    }

                    if (effectiveMorphTargetCount > 0)
                    {
                        drawFlags |= ShaderFeatureFlags.Morph;
                    }

                    if (!depthPrePass && !shadowOnly)
                    {
                        drawFlags |= _frameUploader.ForwardFeatures(objIdx, matInst);
                        if (_options.Strategy == RenderStrategy.Deferred)
                        {
                            drawFlags |= ShaderFeatureFlags.Deferred;
                        }
                    }
                    if (inst.Material.Id == cachedPsoMatId && inst.Mesh.Id == cachedPsoMeshId && drawFlags == cachedPsoFlags)
                    {
                        pipeline = cachedPso;
                        hasStencil = cachedPsoHasStencil;
                        stencilRef = cachedPsoStencilRef;
                    }
                    else
                    {
                        ShaderPassId passId = depthPrePass ? ShaderPassId.DepthPrePass
                            : shadowOnly ? ShaderPassId.ShadowCaster : ShaderPassId.ForwardMain;
                        byte targetLayout = depthPrePass ? PipelineVariantCache.TargetLayoutDepthPrePass : shadowOnly
                            ? PipelineVariantCache.TargetLayoutShadowCaster
                            : _options.Strategy == RenderStrategy.Deferred ? PipelineVariantCache.TargetLayoutGBuffer
                            : PipelineVariantCache.TargetLayoutForwardMain;

                        var state = depthPrePass
                            ? RenderStateKey.Create(matInst.RenderState.CullMode, RhiBlendMode.Opaque,
                                RhiDepthMode.ReadWriteLessEqual,
                                useStencil ? RenderStateKey.StencilPresetTestEqual : RenderStateKey.StencilPresetDisabled)
                            : useStencil
                            ? RenderStateKey.Create(
                                matInst.RenderState.CullMode,
                                matInst.RenderState.BlendMode,
                                matInst.RenderState.DepthMode,
                                RenderStateKey.StencilPresetTestEqual,
                                matInst.RenderState.ColorWriteEnabled,
                                matInst.RenderState.Topology)
                            : matInst.RenderState;

                        if (state.StencilPreset != RenderStateKey.StencilPresetDisabled)
                        {
                            hasStencil = true;
                            stencilRef = useStencil ? view.StencilRef : matInst.StencilRef;
                        }

                        var psoKey = new PipelineVariantKey(
                            matInst.Template.Shader.Id,
                            passId,
                            targetLayout,
                            state,
                            matInst.GetPermutationKey(passId, drawFlags));

                        pipeline = ShaderLibrary.Pipelines.Get(in psoKey);
                        cachedPsoMeshId = inst.Mesh.Id;
                        cachedPsoMatId = inst.Material.Id;
                        cachedPsoFlags = drawFlags;
                        cachedPso = pipeline;
                        cachedPsoHasStencil = hasStencil;
                        cachedPsoStencilRef = stencilRef;
                    }
                }
            }

            // The built-in vertex factory reads palettes and morph pages by object index
            // even on the direct path. Custom vertex passes may need per-draw constants.
            bool canBatch = _frameUploader.GetStagedStaticGroup(s) <= 1
                && matInst is not null
                && !preSkinned
                && ((boneCount == 0 && activeMorphCount == 0)
                    || (ShaderLibrary is not null && matInst.Template.Shader.UsesVisibilityRemapVertexFactory))
                && !useOverrideForDraw;

            if (canBatch)
            {
                if (hasPendingBatch
                    && batchMeshId == inst.Mesh.Id
                    && batchMaterialId == inst.Material.Id
                    && batchPipeline == pipeline
                    && batchIndexStart == indexStart
                    && batchIndexCount == indexCount
                    && batchSupportsGpuVisibility == canUseGpuVisibilityBounds
                    && objIdx == batchStartObjIdx + batchCount)
                {
                    if (canUseGpuVisibilityBounds)
                    {
                        _queue.StoreBounds(batchCount, bounds);
                    }
                    batchCount++;
                    continue;
                }

                if (hasPendingBatch)
                {
                    _queue.FlushViewBatch(cmd, frameCb, viewCbOffset, lightingCb, objectBuf, shadowOnly,
                        ref activePipeline, ref graphicsRootBound,
                        batchPipeline, batchHasStencil, batchStencilRef, batchMatInst!, batchGpuMesh,
                        batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount,
                        _queue.GetBatchBounds(batchSupportsGpuVisibility ? (int)batchCount : 0), in view, ctx,
                        batchSupportsGpuVisibility, viewBit, deferDraws);
                }

                hasPendingBatch = true;
                batchMeshId = inst.Mesh.Id;
                batchMaterialId = inst.Material.Id;
                batchPipeline = pipeline;
                batchIndexStart = indexStart;
                batchIndexCount = indexCount;
                batchStartObjIdx = objIdx;
                batchCount = 1;
                batchGpuMesh = gpuMesh;
                batchMatInst = matInst;
                batchSupportsGpuVisibility = canUseGpuVisibilityBounds;
                if (batchSupportsGpuVisibility)
                {
                    _queue.StoreBounds(0, bounds);
                }
                batchHasStencil = hasStencil;
                batchStencilRef = stencilRef;
                continue;
            }

            if (hasPendingBatch)
            {
                _queue.FlushViewBatch(cmd, frameCb, viewCbOffset, lightingCb, objectBuf, shadowOnly,
                    ref activePipeline, ref graphicsRootBound,
                    batchPipeline, batchHasStencil, batchStencilRef, batchMatInst!, batchGpuMesh,
                    batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount,
                    _queue.GetBatchBounds(batchSupportsGpuVisibility ? (int)batchCount : 0), in view, ctx,
                    batchSupportsGpuVisibility, viewBit, deferDraws);
                hasPendingBatch = false;
            }

            if (deferDraws)
            {
                DrawGpuParams drawParams = matInst is not null
                    ? new DrawGpuParams
                    {
                        BoneCount = boneCount,
                        Morph0 = morph0,
                        DrawFlags = matInst.DrawFlags,
                        Reserved = preSkinned ? 0u : activeMorphCount,
                        Padding1 = preSkinned ? 1u : 0u,
                        MorphTargetCount = effectiveMorphTargetCount,
                        MorphVertexCount = effectiveMorphVertexCount,
                        ObjectIndex = objIdx
                    }
                    : default;
                DrawRootConstants fallbackConstants = default;
                if (matInst is null)
                {
                    _content.TryGetMaterialFallback(inst.Material, out var fallback);
                    fallbackConstants = new DrawRootConstants
                    {
                        BaseColor = fallback.BaseColor,
                        ShadeColor = fallback.ShadeColor,
                        MaterialParams = fallback.MaterialParams,
                        MToonParams = new Vector4(fallback.MToonParams, morph0, boneCount),
                        RimColor = new Vector4(fallback.RimColor.X, fallback.RimColor.Y, fallback.RimColor.Z, fallback.AlphaCutoff),
                        BaseColorTexIdx = uint.MaxValue
                    };
                }

                _queue.QueueDirect(new GeometryDrawQueue.PendingDirectDraw
                {
                    Material = matInst,
                    Draw = drawParams,
                    Fallback = fallbackConstants,
                    Mesh = gpuMesh,
                    Pipeline = pipeline,
                    BoundTexture = boundTex,
                    VertexBuffer = cachedVb,
                    VertexBufferByteOffset = cachedVbOffset,
                    BoneByteOffset = matInst is not null ? 0UL : boneByteOffset,
                    IndexStart = indexStart,
                    IndexCount = indexCount,
                    InstanceCount = 1,
                    ViewBit = viewBit,
                    HasStencil = hasStencil,
                    StencilRef = stencilRef,
                    ShadowOnly = shadowOnly
                });
                continue;
            }

            if (!_encoder.TryConsumeDrawSlot())
            {
                continue;
            }

            if (matInst is not null)
            {
                if (hasStencil)
                {
                    cmd.SetStencilReference(stencilRef);
                }

                if (!useOverrideForDraw && ShaderLibrary is not null && pipeline != activePipeline)
                {
                    cmd.SetPipeline(pipeline);
                    activePipeline = pipeline;
                    graphicsRootBound = false;
                    if (!graphicsRootBound)
                    {
                        cmd.SetConstantBuffer(1, frameCb, viewCbOffset);
                        cmd.SetConstantBuffer(RootSlots.LightingCb, lightingCb, _frameUploader.LightingConstantBufferOffset);
                        cmd.SetShaderResourceBuffer(RootSlots.ObjectData, objectBuf);
                        graphicsRootBound = true;
                    }
                }
                else if (useOverrideForDraw && pipeline != activePipeline)
                {
                    cmd.SetPipeline(pipeline);
                    activePipeline = pipeline;
                }

                _encoder.WriteDrawConstants(cmd, new DrawConstantBlock
                {
                    Material = matInst.Params,
                    Draw = new DrawGpuParams
                    {
                        BoneCount = boneCount,
                        Morph0 = morph0,
                        DrawFlags = matInst.DrawFlags,
                        Reserved = preSkinned ? 0u : activeMorphCount,
                        Padding1 = preSkinned ? 1u : 0u,
                        MorphTargetCount = effectiveMorphTargetCount,
                        MorphVertexCount = effectiveMorphVertexCount,
                        ObjectIndex = objIdx
                    }
                });
            }
            else
            {
                if (useOverrideForDraw && pipeline != activePipeline)
                {
                    cmd.SetPipeline(pipeline);
                    activePipeline = pipeline;
                }

                _content.TryGetMaterialFallback(inst.Material, out var fallback);
                _encoder.WriteFallbackConstants(cmd, new DrawRootConstants
                {
                    BaseColor = fallback.BaseColor,
                    ShadeColor = fallback.ShadeColor,
                    MaterialParams = fallback.MaterialParams,
                    MToonParams = new Vector4(fallback.MToonParams, morph0, boneCount),
                    RimColor = new Vector4(fallback.RimColor.X, fallback.RimColor.Y, fallback.RimColor.Z, fallback.AlphaCutoff),
                    BaseColorTexIdx = uint.MaxValue
                });
            }

            if (!shadowOnly)
            {
                if (matInst is not null)
                {
                    DrawBatchEncoder.BindMaterialTextures(cmd, matInst);
                }
                else
                {
                    cmd.SetTexture(0, boundTex);
                }
            }
            else if (matInst is not null && matInst.Template.Shader.HasCoverage)
            {
                DrawBatchEncoder.BindMaterialTextures(cmd, matInst);
            }
            else
            {
                cmd.SetTexture(0, boundTex);
            }

            _encoder.BindSkinningAndGeometryAndDraw(
                cmd, in gpuMesh, matInst is not null ? 0UL : boneByteOffset, bindSmoothedNormals: true, indexStart, indexCount, instanceCount: 1,
                vertexBufferOverride: cachedVb, vertexBufferByteOffset: cachedVbOffset);
            _encoder.RecordDrawCall();
        }

        if (hasPendingBatch)
        {
            _queue.FlushViewBatch(cmd, frameCb, viewCbOffset, lightingCb, objectBuf, shadowOnly,
                ref activePipeline, ref graphicsRootBound,
                batchPipeline, batchHasStencil, batchStencilRef, batchMatInst!, batchGpuMesh,
                batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount,
                _queue.GetBatchBounds(batchSupportsGpuVisibility ? (int)batchCount : 0), in view, ctx,
                batchSupportsGpuVisibility, viewBit, deferDraws);
        }

        if (useGpuVisibility)
        {
            _queue.DispatchVisibility(ctx, in view, viewBit, pendingVisibilityStart, deferDraws,
                frameCb, viewCbOffset, lightingCb, objectBuf);
        }
    }
}
