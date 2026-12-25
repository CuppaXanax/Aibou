using System.Numerics;
using Aibou.Content;
using Aibou.Core;
using Aibou.Core.Math;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Materials;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.Materials;

namespace Aibou.Rendering.Dispatch;

/// <summary>
/// Dispatches cascaded sun shadow maps, local spot-light shadow atlas tiles, and reflective shadow map (RSM) GI passes.
/// </summary>
internal sealed class ShadowPassDispatcher
{
    private readonly RendererSubsystem _renderer;
    private readonly IRhiDevice _device;
    private readonly IContentManager? _content;
    private readonly FrameObjectUploader _frameUploader;
    private readonly DrawBatchEncoder _encoder;

    private MaterialRegistry? MaterialRegistry => _renderer.Materials;
    private ShaderLibrary? ShaderLibrary => _renderer.ShaderLibrary;
    private LightingFrameBuilder LightingBuilder => _renderer.LightingBuilder;
    private ref LightingConstantBlock LightingBlock => ref _renderer.LightingBlock;

    internal ShadowPassDispatcher(
        RendererSubsystem renderer,
        IRhiDevice device,
        IContentManager? content,
        FrameObjectUploader frameUploader,
        DrawBatchEncoder encoder)
    {
        _renderer = renderer;
        _device = device;
        _content = content;
        _frameUploader = frameUploader;
        _encoder = encoder;
    }

    internal void ExecuteLocalShadowDraws(
        RenderGraphContext ctx,
        RhiTextureHandle localShadowAtlas,
        uint atlasSize,
        bool useCustomMainOverride,
        RhiPipelineHandle shadowOverridePipeline)
    {
        var cmd = ctx.CommandList;
        cmd.SetRenderTargets(ReadOnlySpan<RhiTextureHandle>.Empty, localShadowAtlas);
        cmd.ClearDepthStencil(localShadowAtlas, 1.0f, 0);

        int activeCount = LightingBuilder.ActiveLocalShadowCount;
        if (activeCount <= 0 || _content is null)
        {
            return;
        }

        uint normalizedAtlasSize = ClusterMath.NormalizeLocalShadowAtlasSize(atlasSize);
        uint tileSize = normalizedAtlasSize / 4u;
        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;
        if (useCustomMainOverride)
        {
            activePipeline = shadowOverridePipeline;
            cmd.SetPipeline(activePipeline);
        }

        cmd.SetConstantBuffer(RootSlots.LightingCb, _frameUploader.LightingConstantBuffer, _frameUploader.LightingConstantBufferOffset);
        var frameCb = _frameUploader.CurrentFrameCb;
        var instances = ctx.Scene.GetInstancesSpan();
        cmd.SetShaderResourceBuffer(RootSlots.ObjectData, _frameUploader.CurrentObjectBuffer);

        for (int s = 0; s < activeCount; s++)
        {
            uint ox = (uint)(s & 3) * tileSize;
            uint oy = (uint)(s >> 2) * tileSize;
            cmd.SetViewport(new RhiViewport(ox, oy, tileSize, tileSize));
            cmd.SetScissor(new RhiScissorRect((int)ox, (int)oy, (int)(ox + tileSize), (int)(oy + tileSize)));

            Matrix4x4 spotVp = LightingBuilder.LocalShadowViewProj[s];
            FrustumPlanes frustum = FrustumPlanes.FromViewProjection(in spotVp);
            Matrix4x4 transposedVp = Matrix4x4.Transpose(spotVp);
            ulong viewCbOffset = _frameUploader.UploadViewConstants(_frameUploader.BuildViewConstants(
                default, default, transposedVp, Vector3.Zero, in ctx.Scene.SunLight, Vector4.Zero, default,
                ctx.RenderWidth, ctx.RenderHeight),
                ctx.ViewIndex >= 0 ? FrameObjectUploader.GetViewConstantSlot(ctx.ViewIndex, 1, (int)s) : -1);
            cmd.SetConstantBuffer(1, frameCb, viewCbOffset);

            ExecuteShadowFrustumDraws(ctx, cmd, instances, in frustum, -1, useCustomMainOverride,
                shadowOverridePipeline, ref activePipeline);
        }
    }

    internal void ExecuteShadowCascadeDraws(
        RenderGraphContext ctx,
        RhiTextureHandle shadowDepth,
        uint tileSize,
        bool useCustomMainOverride,
        RhiPipelineHandle shadowOverridePipeline)
    {
        var cmd = ctx.CommandList;
        cmd.SetRenderTargets(ReadOnlySpan<RhiTextureHandle>.Empty, shadowDepth);
        cmd.ClearDepthStencil(shadowDepth, 1.0f, 0);

        if (!ctx.Scene.SunLight.CastsShadows || _content is null)
        {
            return;
        }

        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;
        if (useCustomMainOverride)
        {
            activePipeline = shadowOverridePipeline;
            cmd.SetPipeline(activePipeline);
        }

        cmd.SetConstantBuffer(RootSlots.LightingCb, _frameUploader.LightingConstantBuffer, _frameUploader.LightingConstantBufferOffset);
        var frameCb = _frameUploader.CurrentFrameCb;
        var instances = ctx.Scene.GetInstancesSpan();
        cmd.SetShaderResourceBuffer(RootSlots.ObjectData, _frameUploader.CurrentObjectBuffer);

        ref readonly var cascades = ref LightingBuilder.Cascades;
        for (int c = 0; c < 4; c++)
        {
            uint ox = (uint)(c & 1) * tileSize;
            uint oy = (uint)(c >> 1) * tileSize;
            cmd.SetViewport(new RhiViewport(ox, oy, tileSize, tileSize));
            cmd.SetScissor(new RhiScissorRect((int)ox, (int)oy, (int)(ox + tileSize), (int)(oy + tileSize)));

            Matrix4x4 cascadeVp = c switch
            {
                0 => cascades.ViewProj0,
                1 => cascades.ViewProj1,
                2 => cascades.ViewProj2,
                _ => cascades.ViewProj3
            };
            FrustumPlanes frustum = FrustumPlanes.FromViewProjection(in cascadeVp);
            Matrix4x4 transposedVp = Matrix4x4.Transpose(cascadeVp);
            ulong viewCbOffset = _frameUploader.UploadViewConstants(_frameUploader.BuildViewConstants(
                default, default, transposedVp, Vector3.Zero, in ctx.Scene.SunLight, Vector4.Zero, default,
                ctx.RenderWidth, ctx.RenderHeight),
                ctx.ViewIndex >= 0 ? FrameObjectUploader.GetViewConstantSlot(ctx.ViewIndex, 1, c + 4) : -1);
            cmd.SetConstantBuffer(1, frameCb, viewCbOffset);

            ExecuteShadowFrustumDraws(ctx, cmd, instances, in frustum, c, useCustomMainOverride,
                shadowOverridePipeline, ref activePipeline);
        }
    }

    internal void ExecuteRsmDraws(
        RenderGraphContext ctx,
        RhiTextureHandle rsmAlbedo,
        RhiTextureHandle rsmNormal,
        RhiTextureHandle rsmPosition,
        RhiTextureHandle rsmDepth,
        uint size,
        bool useCustomMainOverride,
        RhiPipelineHandle rsmOverridePipeline)
    {
        var cmd = ctx.CommandList;
        _encoder.SetRsmRenderTargets(cmd, rsmAlbedo, rsmNormal, rsmPosition, rsmDepth);
        cmd.ClearRenderTarget(rsmAlbedo, Color4.Transparent);
        cmd.ClearRenderTarget(rsmNormal, Color4.Transparent);
        cmd.ClearRenderTarget(rsmPosition, Color4.Transparent);
        cmd.ClearDepthStencil(rsmDepth, 1.0f, 0);
        cmd.SetViewport(new RhiViewport(0, 0, size, size));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)size, (int)size));

        LightingBlock.RsmTexIndices = new UInt4(
            _device.GetBindlessIndex(rsmAlbedo).Index,
            _device.GetBindlessIndex(rsmNormal).Index,
            _device.GetBindlessIndex(rsmPosition).Index,
            size);
        _frameUploader.UploadLightingConstants();

        if (_content is null)
        {
            return;
        }

        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;
        if (useCustomMainOverride)
        {
            activePipeline = rsmOverridePipeline;
            cmd.SetPipeline(activePipeline);
        }

        cmd.SetConstantBuffer(RootSlots.LightingCb, _frameUploader.LightingConstantBuffer, _frameUploader.LightingConstantBufferOffset);
        var frameCb = _frameUploader.CurrentFrameCb;
        var instances = ctx.Scene.GetInstancesSpan();
        Matrix4x4 rsmVp = LightingBuilder.RsmViewProj;
        FrustumPlanes rsmFrustum = FrustumPlanes.FromViewProjection(in rsmVp);
        Matrix4x4 rsmVpT = Matrix4x4.Transpose(rsmVp);
        ulong viewCbOffset = _frameUploader.UploadViewConstants(_frameUploader.BuildViewConstants(
            default, default, rsmVpT, Vector3.Zero, in ctx.Scene.SunLight, Vector4.Zero, default,
            ctx.RenderWidth, ctx.RenderHeight),
            ctx.ViewIndex >= 0 ? FrameObjectUploader.GetViewConstantSlot(ctx.ViewIndex, 7, 0) : -1);
        cmd.SetConstantBuffer(1, frameCb, viewCbOffset);
        cmd.SetShaderResourceBuffer(RootSlots.ObjectData, _frameUploader.CurrentObjectBuffer);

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
        int stagedCount = _frameUploader.StagedInstanceCount;
        for (int s = 0; s < stagedCount; s++)
        {
            int i = _frameUploader.GetStagedInstanceIndex(s);
            ref var inst = ref instances[i];
            if (!inst.Active)
            {
                continue;
            }

            if (!_content.TryGetMesh(inst.Mesh, out var mesh) || mesh is null)
            {
                continue;
            }

            if (!_content.TryGetMaterial(inst.Material, out var mat) || mat is null)
            {
                continue;
            }

            MaterialInstance? matInst = MaterialRegistry?.Resolve(inst.Material, mat);
            if (matInst is not null && matInst.RenderState.BlendMode != RhiBlendMode.Opaque)
            {
                continue;
            }

            bool useOverrideForDraw = useCustomMainOverride &&
                !DrawBatchEncoder.RequiresMaterialSurface(matInst);
            if (useCustomMainOverride && !useOverrideForDraw && ShaderLibrary is null)
            {
                continue;
            }

            if (!DrawBatchEncoder.IntersectsMesh(in rsmFrustum, mesh, in inst, matInst))
            {
                continue;
            }

            bool preSkinned = _encoder.TryGetPreSkinnedVertexBuffer(in inst, matInst, out RhiBufferHandle cachedVb, out uint cachedVbOffset);
            uint boneCount = 0;
            ulong boneByteOffset = 0;
            float morph0 = 0f;
            if (!preSkinned && !_encoder.TryResolveDeformation(in inst, out boneCount, out boneByteOffset, out morph0))
            {
                continue;
            }

            if (!_encoder.TryGetOrUploadMesh(inst.Mesh, mesh, out var gpuMesh))
            {
                continue;
            }

            (uint indexStart, uint indexCount) = DrawBatchEncoder.SelectRsmLodRange(mesh);

            if (matInst is not null)
            {
                _encoder.EnsureMaterialTexturesBound(matInst);
            }

            uint objIdx = _frameUploader.GetObjectIndex(i);
            uint activeMorphCount = _frameUploader.GetActiveMorphCount(objIdx);
            RhiTextureHandle boundTex = matInst?.BaseColorTexture ?? RhiTextureHandle.Invalid;

            if (matInst is not null && !useOverrideForDraw && ShaderLibrary is not null)
            {
                ShaderFeatureFlags drawFlags = ShaderFeatureFlags.None;
                if (boneCount > 0)
                {
                    drawFlags |= ShaderFeatureFlags.Skinned;
                }

                if (!preSkinned && gpuMesh.MorphTargetCount > 0)
                {
                    drawFlags |= ShaderFeatureFlags.Morph;
                }

                var rsmState = RenderStateKey.Create(
                    matInst.RenderState.CullMode,
                    RhiBlendMode.Opaque,
                    RhiDepthMode.ReadWriteLessEqual);

                var psoKey = new PipelineVariantKey(
                    matInst.Template.Shader.Id,
                    ShaderPassId.RsmCaster,
                    PipelineVariantCache.TargetLayoutRsmCaster,
                    rsmState,
                    matInst.GetPermutationKey(ShaderPassId.RsmCaster, drawFlags));

                RhiPipelineHandle pipeline = ShaderLibrary.Pipelines.Get(in psoKey);

                bool canBatch = _frameUploader.GetStagedStaticGroup(s) <= 1
                    && !preSkinned
                    && !useOverrideForDraw;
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
                        FlushRsmBatch(cmd, ref activePipeline, batchPipeline, batchMatInst!,
                            batchGpuMesh, batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount);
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
                    continue;
                }

                if (hasPendingBatch)
                {
                    FlushRsmBatch(cmd, ref activePipeline, batchPipeline, batchMatInst!,
                        batchGpuMesh, batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount);
                    hasPendingBatch = false;
                }
            }

            if (!_encoder.TryConsumeDrawSlot())
            {
                continue;
            }

            if (matInst is not null && !useOverrideForDraw && ShaderLibrary is not null)
            {
                ShaderFeatureFlags drawFlags = ShaderFeatureFlags.None;
                if (boneCount > 0)
                {
                    drawFlags |= ShaderFeatureFlags.Skinned;
                }

                if (!preSkinned && gpuMesh.MorphTargetCount > 0)
                {
                    drawFlags |= ShaderFeatureFlags.Morph;
                }

                var rsmState = RenderStateKey.Create(
                    matInst.RenderState.CullMode,
                    RhiBlendMode.Opaque,
                    RhiDepthMode.ReadWriteLessEqual);
                var psoKey = new PipelineVariantKey(
                    matInst.Template.Shader.Id,
                    ShaderPassId.RsmCaster,
                    PipelineVariantCache.TargetLayoutRsmCaster,
                    rsmState,
                    matInst.GetPermutationKey(ShaderPassId.RsmCaster, drawFlags));
                RhiPipelineHandle pipeline = ShaderLibrary.Pipelines.Get(in psoKey);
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
                        DrawFlags = matInst.DrawFlags,
                        Reserved = preSkinned ? 0u : activeMorphCount,
                        Padding1 = preSkinned ? 1u : 0u,
                        MorphTargetCount = preSkinned ? 0u : gpuMesh.MorphTargetCount,
                        MorphVertexCount = preSkinned ? 0u : gpuMesh.MorphVertexCount,
                        ObjectIndex = objIdx
                    }
                });
            }
            else
            {
                if (useOverrideForDraw && rsmOverridePipeline != activePipeline)
                {
                    cmd.SetPipeline(rsmOverridePipeline);
                    activePipeline = rsmOverridePipeline;
                }

                uint baseTexBindless = boundTex.IsValid ? _device.GetBindlessIndex(boundTex).Index : uint.MaxValue;
                _content.TryGetMaterialFallback(inst.Material, out var fallback);
                _encoder.WriteFallbackConstants(cmd, new DrawRootConstants
                {
                    BaseColor = fallback.BaseColor,
                    MToonParams = new Vector4(0f, 0f, morph0, boneCount),
                    RimColor = new Vector4(0f, 0f, 0f, fallback.AlphaCutoff),
                    BaseColorTexIdx = baseTexBindless
                });
            }

            if (matInst is not null && matInst.Template.Shader.HasCoverage)
            {
                DrawBatchEncoder.BindMaterialTextures(cmd, matInst);
            }
            else
            {
                cmd.SetTexture(0, boundTex);
            }
            _encoder.BindSkinningAndGeometryAndDraw(
                cmd, in gpuMesh, matInst is not null && !useOverrideForDraw && ShaderLibrary is not null ? 0UL : boneByteOffset,
                bindSmoothedNormals: false, indexStart, indexCount, instanceCount: 1,
                vertexBufferOverride: preSkinned ? cachedVb : default,
                vertexBufferByteOffset: preSkinned ? cachedVbOffset : 0);
            _encoder.RecordDrawCall();
        }

        if (hasPendingBatch)
        {
            FlushRsmBatch(cmd, ref activePipeline, batchPipeline, batchMatInst!,
                batchGpuMesh, batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount);
        }
    }

    private void FlushRsmBatch(
        IRhiCommandList cmd,
        ref RhiPipelineHandle activePipeline,
        RhiPipelineHandle pipeline,
        MaterialInstance matInst,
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
            Material = matInst.Params,
            Draw = new DrawGpuParams
            {
                BoneCount = 0,
                Morph0 = 0f,
                DrawFlags = matInst.DrawFlags,
                Reserved = 0,
                MorphTargetCount = gpuMesh.MorphTargetCount,
                MorphVertexCount = gpuMesh.MorphVertexCount,
                ObjectIndex = startObjectIndex
            }
        });
        if (matInst.Template.Shader.HasCoverage)
        {
            DrawBatchEncoder.BindMaterialTextures(cmd, matInst);
        }
        else
        {
            cmd.SetTexture(0, matInst.BaseColorTexture);
        }
        _encoder.BindSkinningAndGeometryAndDraw(
            cmd, in gpuMesh, boneByteOffset: 0UL, bindSmoothedNormals: false,
            indexStart, indexCount, instanceCount);
        _encoder.RecordDrawCall();
    }

    private void ExecuteShadowFrustumDraws(
        RenderGraphContext ctx,
        IRhiCommandList cmd,
        Span<RenderInstance> instances,
        in FrustumPlanes frustum,
        int cascadeIndex,
        bool useCustomMainOverride,
        RhiPipelineHandle shadowOverridePipeline,
        ref RhiPipelineHandle activePipeline)
    {
        if (_content is null)
        {
            return;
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
        bool batchAlphaTest = false;
        bool batchHasCoverage = false;

        int opaqueCount = _frameUploader.OpaqueStagedCount;
        uint cachedMeshId = 0;
        GpuMeshRecord cachedGpuMesh = default;
        uint cachedPsoMeshId = 0;
        uint cachedPsoMatId = 0;
        ShaderFeatureFlags cachedPsoFlags = (ShaderFeatureFlags)uint.MaxValue;
        RhiPipelineHandle cachedPso = RhiPipelineHandle.Invalid;
        uint cachedTexMatId = 0;

        for (int s = 0; s < opaqueCount; s++)
        {
            int i = _frameUploader.GetStagedInstanceIndex(s);
            ref var inst = ref instances[i];
            if (!inst.Active || (ctx.ViewIndex >= 0 && (inst.ViewMask & ctx.CullMask) == 0))
            {
                continue;
            }

            ref readonly var resolved = ref _frameUploader.GetStagedResolved(i);
            if (!resolved.IsOpaque)
            {
                continue;
            }

            var mesh = resolved.Mesh;
            MaterialInstance? matInst = resolved.Material;
            if (matInst is null &&
                _content.TryGetMaterial(inst.Material, out var fallbackMat) &&
                fallbackMat is not null)
            {
                matInst = MaterialRegistry?.Resolve(inst.Material, fallbackMat);
            }

            bool useOverrideForDraw = useCustomMainOverride &&
                !DrawBatchEncoder.RequiresMaterialSurface(matInst);
            if (useCustomMainOverride && !useOverrideForDraw && ShaderLibrary is null)
            {
                continue;
            }

            if (!DrawBatchEncoder.IntersectsMesh(in frustum, mesh, in inst, matInst))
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
                int lodIdx = cascadeIndex >= 2
                    ? mesh.Lods.Length - 1
                    : _frameUploader.GetStagedLod(s);
                if (cascadeIndex == 1)
                {
                    lodIdx = System.Math.Min(mesh.Lods.Length - 1, lodIdx + cascadeIndex);
                }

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

            bool alphaTest = matInst is not null && (matInst.Features & ShaderFeatureFlags.AlphaTest) != 0;
            bool hasCoverage = matInst?.Template.Shader.HasCoverage == true;
            if ((alphaTest || hasCoverage) && matInst is not null && inst.Material.Id != cachedTexMatId)
            {
                _encoder.EnsureMaterialTexturesBound(matInst);
                cachedTexMatId = inst.Material.Id;
            }

            uint objIdx = _frameUploader.GetObjectIndex(i);
            uint activeMorphCount = preSkinned ? 0u : _frameUploader.GetActiveMorphCount(objIdx);

            RhiPipelineHandle pipeline = useOverrideForDraw ? shadowOverridePipeline : activePipeline;
            if (matInst is not null && !useOverrideForDraw && ShaderLibrary is not null)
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

                if (inst.Material.Id == cachedPsoMatId && inst.Mesh.Id == cachedPsoMeshId && drawFlags == cachedPsoFlags)
                {
                    pipeline = cachedPso;
                }
                else
                {
                    var shadowState = RenderStateKey.Create(
                        matInst.RenderState.CullMode,
                        RhiBlendMode.Opaque,
                        RhiDepthMode.ReadWriteLessEqual);

                    var psoKey = new PipelineVariantKey(
                        matInst.Template.Shader.Id,
                        ShaderPassId.ShadowCaster,
                        PipelineVariantCache.TargetLayoutShadowCaster,
                        shadowState,
                        matInst.GetPermutationKey(ShaderPassId.ShadowCaster, drawFlags));

                    pipeline = ShaderLibrary.Pipelines.Get(in psoKey);
                    cachedPsoMeshId = inst.Mesh.Id;
                    cachedPsoMatId = inst.Material.Id;
                    cachedPsoFlags = drawFlags;
                    cachedPso = pipeline;
                }
            }

            bool canBatch = _frameUploader.GetStagedStaticGroup(s) <= 1
                && matInst is not null
                && !preSkinned
                && !useOverrideForDraw
                && ShaderLibrary is not null;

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
                    FlushShadowBatch(cmd, ref activePipeline,
                        batchPipeline, batchMatInst!, batchAlphaTest, batchHasCoverage, batchGpuMesh,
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
                batchMatInst = matInst;
                batchAlphaTest = alphaTest;
                batchHasCoverage = hasCoverage;
                continue;
            }

            if (hasPendingBatch)
            {
                FlushShadowBatch(cmd, ref activePipeline,
                    batchPipeline, batchMatInst!, batchAlphaTest, batchHasCoverage, batchGpuMesh,
                    batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount);
                hasPendingBatch = false;
            }

            if (!_encoder.TryConsumeDrawSlot())
            {
                continue;
            }

            if (matInst is not null && !useOverrideForDraw && ShaderLibrary is not null)
            {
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
                        Reserved = activeMorphCount,
                        Padding1 = preSkinned ? 1u : 0u,
                        MorphTargetCount = effectiveMorphTargetCount,
                        MorphVertexCount = effectiveMorphVertexCount,
                        ObjectIndex = objIdx
                    }
                });
                if (alphaTest)
                {
                    cmd.SetTexture(0, matInst.BaseColorTexture);
                }
                if (hasCoverage)
                {
                    DrawBatchEncoder.BindMaterialTextures(cmd, matInst);
                }
            }
            else
            {
                if (useOverrideForDraw && shadowOverridePipeline != activePipeline)
                {
                    cmd.SetPipeline(shadowOverridePipeline);
                    activePipeline = shadowOverridePipeline;
                }

                _encoder.WriteFallbackConstants(cmd, new DrawRootConstants
                {
                    MToonParams = new Vector4(0f, 0f, morph0, boneCount),
                    BaseColorTexIdx = uint.MaxValue
                });
            }

            _encoder.BindSkinningAndGeometryAndDraw(
                cmd, in gpuMesh, matInst is not null && !useOverrideForDraw && ShaderLibrary is not null ? 0UL : boneByteOffset, bindSmoothedNormals: false, indexStart, indexCount, instanceCount: 1,
                vertexBufferOverride: cachedVb, vertexBufferByteOffset: cachedVbOffset);
            _encoder.RecordDrawCall(isShadow: true);
        }

        if (hasPendingBatch)
        {
            FlushShadowBatch(cmd, ref activePipeline,
                batchPipeline, batchMatInst!, batchAlphaTest, batchHasCoverage, batchGpuMesh,
                batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount);
        }
    }

    private void FlushShadowBatch(
        IRhiCommandList cmd,
        ref RhiPipelineHandle activePipeline,
        RhiPipelineHandle pipeline,
        MaterialInstance matInst,
        bool alphaTest,
        bool hasCoverage,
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
            Material = matInst.Params,
            Draw = new DrawGpuParams
            {
                BoneCount = 0,
                Morph0 = 0f,
                Reserved = 0,
                MorphTargetCount = gpuMesh.MorphTargetCount,
                MorphVertexCount = gpuMesh.MorphVertexCount,
                ObjectIndex = startObjectIndex
            }
        });
        if (alphaTest)
        {
            cmd.SetTexture(0, matInst.BaseColorTexture);
        }
        if (hasCoverage)
        {
            DrawBatchEncoder.BindMaterialTextures(cmd, matInst);
        }

        _encoder.BindSkinningAndGeometryAndDraw(
            cmd, in gpuMesh, boneByteOffset: 0, bindSmoothedNormals: false, indexStart, indexCount, instanceCount);
        _encoder.RecordDrawCall(isShadow: true);
    }
}
