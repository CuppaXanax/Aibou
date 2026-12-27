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

internal sealed class OutlineDispatcher
    : GeometryDispatchContext
{
    internal OutlineDispatcher(
        RendererSubsystem renderer,
        RendererOptions options,
        IContentManager? content,
        FrameObjectUploader frameUploader,
        DrawBatchEncoder encoder)
        : base(renderer, options, content, frameUploader, encoder)
    {
    }

    internal void ExecuteOutlineDraws(
        RenderGraphContext ctx,
        RhiTextureHandle hdrColor,
        RhiTextureHandle motionVectors,
        RhiTextureHandle indirectColor,
        RhiTextureHandle normalDepth,
        RhiTextureHandle depth)
    {
        int viewCount = System.Math.Max(1, ctx.Scene.ViewCount);
        if (_content is null || MaterialRegistry is null || ShaderLibrary is null)
        {
            return;
        }

        var cmd = ctx.CommandList;
        _encoder.SetMainRenderTargets(cmd, hdrColor, motionVectors, indirectColor, normalDepth, depth);
        var instances = ctx.Scene.GetInstancesSpan();
        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;
        var frameCb = _frameUploader.CurrentFrameCb;
        cmd.SetShaderResourceBuffer(RootSlots.ObjectData, _frameUploader.CurrentObjectBuffer);

        for (int v = 0; v < viewCount; v++)
        {
            RenderView view = ctx.Scene.ViewCount == 0
                ? RenderView.FromCamera(in ctx.Scene.Camera) : ctx.Scene.Views[v];
            bool useStencil = (view.Flags & RenderViewFlags.StencilTestEqual) != 0;
            if (useStencil)
            {
                cmd.SetStencilReference(view.StencilRef);
            }

            Matrix4x4 cullingViewProj = view.UnjitteredViewProj != default ? view.UnjitteredViewProj : view.ViewProj;
            FrustumPlanes frustum = FrustumPlanes.FromViewProjection(in cullingViewProj, view.CullingJitterMarginNdc);
            RhiViewport viewport = view.Viewport.Width > 0 && view.Viewport.Height > 0
                ? view.Viewport : new RhiViewport(0, 0, _options.RenderWidth, _options.RenderHeight);
            cmd.SetViewport(in viewport);
            cmd.SetScissor(new RhiScissorRect((int)viewport.X, (int)viewport.Y,
                (int)(viewport.X + viewport.Width), (int)(viewport.Y + viewport.Height)));
            ulong viewCbOffset = _frameUploader.UploadViewConstants(_frameUploader.BuildViewConstants(
                Matrix4x4.Transpose(view.ViewProj),
                Matrix4x4.Transpose(view.PrevViewProj),
                Matrix4x4.Transpose(ctx.Scene.SunLight.LightViewProjection),
                view.Position,
                in ctx.Scene.SunLight,
                new Vector4(0f,
                    (view.Flags & RenderViewFlags.NoMotionVectors) != 0 ? 1f : 0f,
                    (float)ctx.TotalTimeSeconds, 0f),
                view.Viewport,
                ctx.RenderWidth,
                ctx.RenderHeight),
                ctx.ViewIndex >= 0 ? FrameObjectUploader.GetViewConstantSlot(ctx.ViewIndex, 5, v) : -1);
            cmd.SetConstantBuffer(1, frameCb, viewCbOffset);
            uint viewBit = 1u << v;
            uint cullMask = view.CullMask == 0 ? uint.MaxValue : view.CullMask;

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

            int opaqueCount = _frameUploader.OpaqueStagedCount;
            for (int s = 0; s < opaqueCount; s++)
            {
                int i = _frameUploader.GetStagedInstanceIndex(s);
                ref readonly RenderInstance inst = ref instances[i];
                if (!inst.Active || (inst.ViewMask & viewBit & cullMask & ctx.CullMask) == 0)
                {
                    continue;
                }

                ref readonly var resolved = ref _frameUploader.GetStagedResolved(i);
                if (!resolved.HasOutline || resolved.Material is null)
                {
                    continue;
                }

                MaterialInstance mat = resolved.Material;
                AibouMesh mesh = resolved.Mesh;
                if (!DrawBatchEncoder.IntersectsBounds(in frustum, _frameUploader.GetStagedBounds(s)))
                {
                    continue;
                }

                if (_options.OutlineMaxDistance > 0f)
                {
                    Vector3 center = Vector3.Transform(mesh.Bounds.Center, inst.WorldMatrix);
                    float displacementMargin = DrawBatchEncoder.GetExpandedLocalBoundsRadius(mesh, in inst, mat) -
                        DrawBatchEncoder.GetExpandedLocalBoundsRadius(mesh, in inst, material: null);
                    float displacementScale = DrawBatchEncoder.RequiresVertexModifier(mat)
                        ? DrawBatchEncoder.GetConservativeWorldScale(in inst.WorldMatrix)
                        : DrawBatchEncoder.GetWorldScale(in inst.WorldMatrix);
                    float distanceLimit = _options.OutlineMaxDistance +
                        System.MathF.Max(0f, displacementMargin) * displacementScale;
                    if (Vector3.DistanceSquared(view.Position, center) >
                        distanceLimit * distanceLimit)
                    {
                        continue;
                    }
                }

                _encoder.EnsureMaterialTexturesBound(mat);

                // Hull extrusion needs the original smoothed normal and both skinned normal histories.
                if (!_encoder.TryResolveDeformation(in inst, out uint boneCount, out _, out float morph0))
                {
                    continue;
                }

                if (!_encoder.TryGetOrUploadMesh(inst.Mesh, mesh, out GpuMeshRecord gpuMesh))
                {
                    continue;
                }

                uint indexStart = 0;
                uint indexCount = (uint)mesh.Indices.Length;
                if (mesh.Lods.Length > 0)
                {
                    int lod = _frameUploader.GetStagedLod(s);
                    indexStart = mesh.Lods[lod].IndexOffset;
                    indexCount = mesh.Lods[lod].IndexCount;
                }

                uint objIdx = _frameUploader.GetObjectIndex(i);
                uint activeMorphCount = _frameUploader.GetActiveMorphCount(objIdx);

                ShaderFeatureFlags features = ShaderFeatureFlags.None;
                if (boneCount > 0)
                {
                    features |= ShaderFeatureFlags.Skinned;
                }

                if (gpuMesh.MorphTargetCount > 0)
                {
                    features |= ShaderFeatureFlags.Morph;
                }

                if ((mat.Features & ShaderFeatureFlags.AlphaTest) != 0)
                {
                    features |= ShaderFeatureFlags.AlphaTest;
                }

                var state = RenderStateKey.Create(RhiCullMode.Front, RhiBlendMode.Opaque, RhiDepthMode.ReadWriteLessEqual,
                    useStencil ? RenderStateKey.StencilPresetTestEqual : RenderStateKey.StencilPresetDisabled);
                ShaderAsset? outlineAsset = mat.Template.Shader.GetPass(ShaderPassId.Outline) is not null
                    ? mat.Template.Shader
                    : ShaderLibrary.FindByName(ShaderLibrary.StandardTemplateName);
                if (DrawBatchEncoder.RequiresMaterialSurface(mat) &&
                    outlineAsset == ShaderLibrary.FindByName(ShaderLibrary.StandardTemplateName))
                {
                    continue;
                }

                if (outlineAsset is null)
                {
                    continue;
                }

                var permutation = ShaderVariantPlanner.Normalize(features, mat.Template.ShadingModel,
                    outlineAsset.SupportedFeatures, ShaderPassId.Outline);
                var key = new PipelineVariantKey(outlineAsset.Id, ShaderPassId.Outline,
                    PipelineVariantCache.TargetLayoutOutline, state, permutation);
                RhiPipelineHandle pipeline = ShaderLibrary.Pipelines.Get(in key);

                bool canBatch = _frameUploader.GetStagedStaticGroup(s) <= 1;
                if (canBatch)
                {
                    if (hasPendingBatch
                        && batchMeshId == inst.Mesh.Id
                        && batchMaterialId == inst.Material.Id
                        && batchPipeline == pipeline
                        && batchIndexStart == indexStart
                        && batchIndexCount == indexCount
                        && objIdx == batchStartObjIdx + batchCount)
                    {
                        batchCount++;
                        continue;
                    }

                    if (hasPendingBatch)
                    {
                        FlushOutlineBatch(cmd, ref activePipeline, batchPipeline, batchMatInst!, batchGpuMesh,
                            batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount);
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
                    batchMatInst = mat;
                    continue;
                }

                if (hasPendingBatch)
                {
                    FlushOutlineBatch(cmd, ref activePipeline, batchPipeline, batchMatInst!, batchGpuMesh,
                        batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount);
                    hasPendingBatch = false;
                }

                if (!_encoder.TryConsumeDrawSlot())
                {
                    continue;
                }

                if (pipeline != activePipeline)
                {
                    cmd.SetPipeline(pipeline);
                    activePipeline = pipeline;
                }

                _encoder.WriteDrawConstants(cmd, new DrawConstantBlock
                {
                    Material = mat.Params,
                    Draw = new DrawGpuParams
                    {
                        BoneCount = boneCount,
                        Morph0 = morph0,
                        DrawFlags = mat.DrawFlags,
                        Reserved = activeMorphCount,
                        MorphTargetCount = gpuMesh.MorphTargetCount,
                        MorphVertexCount = gpuMesh.MorphVertexCount,
                        ObjectIndex = objIdx
                    }
                });
                DrawBatchEncoder.BindMaterialTextures(cmd, mat);
                _encoder.BindSkinningAndGeometryAndDraw(
                    cmd, in gpuMesh, boneByteOffset: 0UL, bindSmoothedNormals: true, indexStart, indexCount, instanceCount: 1);
                _encoder.RecordDrawCall();
            }

            if (hasPendingBatch)
            {
                FlushOutlineBatch(cmd, ref activePipeline, batchPipeline, batchMatInst!, batchGpuMesh,
                    batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount);
            }
        }
    }

    private void FlushOutlineBatch(
        IRhiCommandList cmd,
        ref RhiPipelineHandle activePipeline,
        RhiPipelineHandle pipeline,
        MaterialInstance mat,
        GpuMeshRecord gpuMesh,
        uint indexStart,
        uint indexCount,
        uint startObjectIndex,
        uint instanceCount)
    {
        if (!_encoder.TryConsumeDrawSlot())
        {
            return;
        }

        if (pipeline != activePipeline)
        {
            cmd.SetPipeline(pipeline);
            activePipeline = pipeline;
        }

        _encoder.WriteDrawConstants(cmd, new DrawConstantBlock
        {
            Material = mat.Params,
            Draw = new DrawGpuParams
            {
                BoneCount = 0,
                Morph0 = 0f,
                DrawFlags = mat.DrawFlags,
                Reserved = 0,
                MorphTargetCount = gpuMesh.MorphTargetCount,
                MorphVertexCount = gpuMesh.MorphVertexCount,
                ObjectIndex = startObjectIndex
            }
        });
        DrawBatchEncoder.BindMaterialTextures(cmd, mat);
        _encoder.BindSkinningAndGeometryAndDraw(
            cmd, in gpuMesh, boneByteOffset: 0UL, bindSmoothedNormals: true, indexStart, indexCount, instanceCount);
        _encoder.RecordDrawCall();
    }
}
