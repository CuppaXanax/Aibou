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

internal sealed class TransparentDispatcher
    : GeometryDispatchContext
{
    internal TransparentDispatcher(
        RendererSubsystem renderer,
        RendererOptions options,
        IContentManager? content,
        FrameObjectUploader frameUploader,
        DrawBatchEncoder encoder)
        : base(renderer, options, content, frameUploader, encoder)
    {
        _transparentSortScratch = new TransparentDrawSortKey[options.UseDefault3DPasses
            ? System.Math.Max(64, options.MaxSceneInstances)
            : 1];
    }


    private readonly TransparentDrawSortKey[] _transparentSortScratch;

    internal void ExecuteTransparentDraws(RenderGraphContext ctx, in RenderView view, uint viewBit)
    {
        if (_content is null || MaterialRegistry is null || ShaderLibrary is null)
        {
            return;
        }

        var cmd = ctx.CommandList;
        bool useStencil = (view.Flags & RenderViewFlags.StencilTestEqual) != 0;
        if (useStencil)
        {
            cmd.SetStencilReference(view.StencilRef);
        }

        var instances = ctx.Scene.GetInstancesSpan();
        uint cullMask = (view.CullMask == 0 ? uint.MaxValue : view.CullMask) & ctx.CullMask;
        Matrix4x4 cullingViewProj = view.UnjitteredViewProj != default ? view.UnjitteredViewProj : view.ViewProj;
        FrustumPlanes frustum = FrustumPlanes.FromViewProjection(in cullingViewProj, view.CullingJitterMarginNdc);
        int sortCount = 0;

        int transparentStart = _frameUploader.OpaqueStagedCount;
        int stagedCount = _frameUploader.StagedInstanceCount;
        for (int s = transparentStart; s < stagedCount && sortCount < _transparentSortScratch.Length; s++)
        {
            int i = _frameUploader.GetStagedInstanceIndex(s);
            ref readonly var inst = ref instances[i];
            if (!inst.Active)
            {
                continue;
            }

            if ((inst.ViewMask & viewBit) == 0 || (inst.ViewMask & cullMask) == 0)
            {
                continue;
            }

            ref readonly var resolved = ref _frameUploader.GetStagedResolved(i);
            if (!resolved.IsTransparent || resolved.Material is null)
            {
                continue;
            }

            var matInst = resolved.Material;
            var mesh = resolved.Mesh;
            MaterialDomain domain = inst.ResolveDomain(matInst);
            if (domain == MaterialDomain.Canvas)
            {
                // Screen-space rectangles bypass world culling and follow all world transparency, in submission order.
                _transparentSortScratch[sortCount++] = new TransparentDrawSortKey(i, -1f - inst.Id);
                continue;
            }
            if (!DrawBatchEncoder.IntersectsBounds(in frustum, _frameUploader.GetStagedBounds(s)))
            {
                continue;
            }

            if (_options.TransparentMinScreenRadiusPx > 0f &&
                GetProjectedSphereRadiusPixels(mesh, in inst, in view, resolved.Material) < _options.TransparentMinScreenRadiusPx)
            {
                continue;
            }

            Vector3 worldPos = inst.WorldMatrix.Translation;
            float distSq = domain == MaterialDomain.Decal
                ? float.PositiveInfinity : Vector3.DistanceSquared(view.Position, worldPos);
            _transparentSortScratch[sortCount++] = new TransparentDrawSortKey(i, distSq);
        }

        if (sortCount == 0)
        {
            return;
        }

        MemoryExtensions.Sort(_transparentSortScratch.AsSpan(0, sortCount), default(TransparentDrawSortKeyComparer));

        var frameCb = _frameUploader.CurrentFrameCb;
        bool useClustered = ShouldUseClusteredForView(ctx, in view);
        ulong viewCbOffset = _frameUploader.UploadViewConstants(_frameUploader.BuildViewConstants(
            Matrix4x4.Transpose(view.ViewProj),
            Matrix4x4.Transpose(view.PrevViewProj),
            Matrix4x4.Transpose(ctx.Scene.SunLight.LightViewProjection),
            view.Position,
            in ctx.Scene.SunLight,
            new Vector4(_renderer.LightingBuilder.LocalLightCount, 1f, (float)ctx.TotalTimeSeconds, useClustered ? 1f : 0f),
            view.Viewport,
            ctx.RenderWidth,
            ctx.RenderHeight),
            ctx.ViewIndex >= 0
                ? FrameObjectUploader.GetViewConstantSlot(
                    ctx.ViewIndex, 6, BitOperations.TrailingZeroCount(viewBit))
                : -1);
        cmd.SetConstantBuffer(1, frameCb, viewCbOffset);
        cmd.SetShaderResourceBuffer(RootSlots.ObjectData, _frameUploader.CurrentObjectBuffer);
        RHIPipelineHandle activePipeline = RHIPipelineHandle.Invalid;

        for (int sIdx = 0; sIdx < sortCount; sIdx++)
        {
            int idx = _transparentSortScratch[sIdx].InstanceIndex;
            ref var inst = ref instances[idx];
            if (!_content.TryGetMesh(inst.Mesh, out var mesh) || mesh is null)
            {
                continue;
            }

            if (!_content.TryGetMaterial(inst.Material, out var mat) || mat is null)
            {
                continue;
            }

            if (!_encoder.TryResolveDeformation(in inst, out uint boneCount, out ulong boneByteOffset, out float morph0))
            {
                continue;
            }

            if (!_encoder.TryConsumeDrawSlot())
            {
                continue;
            }

            if (!_encoder.TryGetOrUploadMesh(inst.Mesh, mesh, out var gpuMesh))
            {
                continue;
            }

            uint indexStart = 0;
            uint indexCount = (uint)mesh.Indices.Length;
            if (mesh.Lods.Length > 0)
            {
                int lodIdx = _frameUploader.GetInstanceLod(idx);
                var lod = mesh.Lods[lodIdx];
                indexStart = lod.IndexOffset;
                indexCount = lod.IndexCount;
            }

            var matInst = MaterialRegistry.Resolve(inst.Material, mat);
            _encoder.EnsureMaterialTexturesBound(matInst);

            uint objIdx = _frameUploader.GetObjectIndex(idx);
            uint activeMorphCount = _frameUploader.GetActiveMorphCount(objIdx);

            ShaderFeatureFlags drawFlags = _frameUploader.ForwardFeatures(objIdx, matInst);
            if (boneCount > 0)
            {
                drawFlags |= ShaderFeatureFlags.Skinned;
            }

            if (gpuMesh.MorphTargetCount > 0)
            {
                drawFlags |= ShaderFeatureFlags.Morph;
            }

            var state = inst.DrawDomain != default
                ? RenderStateKey.Create(RHICullMode.None,
                    matInst.RenderState.BlendMode == RHIBlendMode.Additive ? RHIBlendMode.Additive : RHIBlendMode.AlphaBlend,
                    RHIDepthMode.ReadOnlyLessEqual, useStencil ? RenderStateKey.StencilPresetTestEqual : RenderStateKey.StencilPresetDisabled)
                : useStencil
                ? RenderStateKey.Create(
                    matInst.RenderState.CullMode,
                    matInst.RenderState.BlendMode,
                    RHIDepthMode.ReadOnlyLessEqual,
                    RenderStateKey.StencilPresetTestEqual,
                    colorWrite: true,
                    topology: matInst.RenderState.Topology)
                : matInst.RenderState.StencilPreset == RenderStateKey.StencilPresetDisabled
                    ? RenderStateKey.Create(
                        matInst.RenderState.CullMode,
                        matInst.RenderState.BlendMode,
                        RHIDepthMode.ReadOnlyLessEqual,
                        colorWrite: true,
                        topology: matInst.RenderState.Topology)
                    : matInst.RenderState;

            if (state.StencilPreset != RenderStateKey.StencilPresetDisabled)
            {
                cmd.SetStencilReference(useStencil ? view.StencilRef : matInst.StencilRef);
            }

            var psoKey = new PipelineVariantKey(
                matInst.Template.Shader.Id,
                ShaderPassId.Transparent,
                PipelineVariantCache.TargetLayoutTransparent,
                state,
                matInst.GetPermutationKey(ShaderPassId.Transparent, drawFlags));

            RHIPipelineHandle pipeline = ShaderLibrary.Pipelines.Get(in psoKey);
            if (pipeline != activePipeline)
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
                    DrawFlags = matInst.DrawFlags | ((uint)inst.ResolveDomain(matInst) << 16),
                    Reserved = activeMorphCount,
                    MorphTargetCount = gpuMesh.MorphTargetCount,
                    MorphVertexCount = gpuMesh.MorphVertexCount,
                    ObjectIndex = objIdx
                }
            });
            DrawBatchEncoder.BindMaterialTextures(cmd, matInst);
            _encoder.BindSkinningAndGeometryAndDraw(
                cmd, in gpuMesh, boneByteOffset: 0UL, bindSmoothedNormals: false, indexStart, indexCount, instanceCount: 1);
            _encoder.RecordDrawCall();
        }
    }
}
