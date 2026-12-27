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

internal sealed class GeometryDrawQueue
    : GeometryDispatchContext, IDisposable
{
    internal GeometryDrawQueue(
        RendererSubsystem renderer,
        RendererOptions options,
        IContentManager? content,
        FrameObjectUploader frameUploader,
        DrawBatchEncoder encoder)
        : base(renderer, options, content, frameUploader, encoder)
    {
        _gpuVisibility = new GpuSceneVisibility(
            renderer.RhiDevice, renderer.EffectiveCapabilities,
            checked(options.MaxSceneInstances * RenderScene.MaxViews), options.RenderWidth, options.RenderHeight,
            options.EnableDepthPrePass && !options.ForceDepthOnlyBaselineForTests, options.EnableGpuSceneVisibilityReadback);
        _batchBoundsScratch = _gpuVisibility.IsEnabled ? new Vector4[options.MaxSceneInstances] : Array.Empty<Vector4>();
        _pendingVisibilityBatches = _gpuVisibility.IsEnabled
            ? new PendingVisibilityBatch[checked(options.MaxSceneInstances * RenderScene.MaxViews)]
            : Array.Empty<PendingVisibilityBatch>();
        _pendingDirectDraws = _gpuVisibility.IsEnabled
            ? new PendingDirectDraw[checked(options.MaxSceneInstances * RenderScene.MaxViews)]
            : Array.Empty<PendingDirectDraw>();
    }

    private readonly GpuSceneVisibility _gpuVisibility;
    private readonly Vector4[] _batchBoundsScratch;
    private readonly PendingVisibilityBatch[] _pendingVisibilityBatches;
    private int _pendingVisibilityBatchCount;
    private readonly PendingDirectDraw[] _pendingDirectDraws;
    private int _pendingDirectDrawCount;
    private readonly ulong[] _preparedViewCbOffsets = new ulong[RenderScene.MaxViews];
    private readonly ulong[] _preparedViewLightingOffsets = new ulong[RenderScene.MaxViews];
    private RhiBufferHandle _preparedVisibilityArguments;

    private struct PendingVisibilityBatch
    {
        public RhiPipelineHandle Pipeline;
        public MaterialInstance Material;
        public GpuMeshRecord Mesh;
        public uint IndexStart;
        public uint IndexCount;
        public uint ObjectIndex;
        public uint InstanceCount;
        public uint ArgumentOffset;
        public uint RemapOffset;
        public uint ViewBit;
        public bool HasStencil;
        public byte StencilRef;
        public bool IndirectReady;
    }

    internal struct PendingDirectDraw
    {
        public MaterialInstance? Material;
        public DrawGpuParams Draw;
        public DrawRootConstants Fallback;
        public GpuMeshRecord Mesh;
        public RhiPipelineHandle Pipeline;
        public RhiTextureHandle BoundTexture;
        public RhiBufferHandle VertexBuffer;
        public uint VertexBufferByteOffset;
        public ulong BoneByteOffset;
        public uint IndexStart;
        public uint IndexCount;
        public uint InstanceCount;
        public uint ViewBit;
        public bool HasStencil;
        public byte StencilRef;
        public bool ShadowOnly;
    }

    internal void Initialize()
    {
        if (_renderer.Compiler is { } compiler)
        {
            _gpuVisibility.Initialize(compiler);
        }
    }

    internal void BeginFrame(int slot)
    {
        _gpuVisibility.BeginFrame(slot);
        _pendingVisibilityBatchCount = 0;
        _pendingDirectDrawCount = 0;
        _preparedVisibilityArguments = RhiBufferHandle.Invalid;
    }

    internal void BeginVisibilityPreparation()
    {
        _pendingVisibilityBatchCount = 0;
        _pendingDirectDrawCount = 0;
        _preparedVisibilityArguments = RhiBufferHandle.Invalid;
    }

    internal void ExecuteDeferredVisibilityDraws(RenderGraphContext ctx, uint viewBit)
    {
        if (_content is null)
        {
            return;
        }

        int viewSlot = GetViewSlot(viewBit);
        ulong viewCbOffset = _preparedViewCbOffsets[viewSlot];
        ulong lightingCbOffset = _preparedViewLightingOffsets[viewSlot];
        var cmd = ctx.CommandList;
        var frameCb = _frameUploader.CurrentFrameCb;
        var lightingCb = _frameUploader.LightingConstantBuffer;
        var objectBuf = _frameUploader.CurrentObjectBuffer;
        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;

        for (int i = 0; i < _pendingDirectDrawCount; i++)
        {
            ref readonly var draw = ref _pendingDirectDraws[i];
            if (draw.ViewBit != viewBit || !_encoder.TryConsumeDrawSlot())
            {
                continue;
            }

            if (draw.HasStencil)
            {
                cmd.SetStencilReference(draw.StencilRef);
            }

            if (draw.Pipeline != activePipeline)
            {
                cmd.SetPipeline(draw.Pipeline);
                activePipeline = draw.Pipeline;
                cmd.SetConstantBuffer(1, frameCb, viewCbOffset);
                cmd.SetConstantBuffer(RootSlots.LightingCb, lightingCb, lightingCbOffset);
                cmd.SetShaderResourceBuffer(RootSlots.ObjectData, objectBuf);
            }

            if (draw.Material is { } material)
            {
                _encoder.WriteDrawConstants(cmd, new DrawConstantBlock
                {
                    Material = material.Params,
                    Draw = draw.Draw
                });
                if (!draw.ShadowOnly)
                {
                    DrawBatchEncoder.BindMaterialTextures(cmd, material);
                }
                else if (material.Template.Shader.HasCoverage)
                {
                    DrawBatchEncoder.BindMaterialTextures(cmd, material);
                }
                else
                {
                    cmd.SetTexture(0, draw.BoundTexture);
                }
            }
            else
            {
                _encoder.WriteFallbackConstants(cmd, draw.Fallback);
                cmd.SetTexture(0, draw.BoundTexture);
            }

            _encoder.BindSkinningAndGeometryAndDraw(
                cmd, in draw.Mesh, draw.BoneByteOffset, bindSmoothedNormals: true,
                draw.IndexStart, draw.IndexCount, draw.InstanceCount,
                vertexBufferOverride: draw.VertexBuffer,
                vertexBufferByteOffset: draw.VertexBufferByteOffset);
            _encoder.RecordDrawCall();
        }

        FlushQueuedVisibilityBatches(cmd, frameCb, viewCbOffset, lightingCbOffset, lightingCb, objectBuf,
            viewBit, ctx, _preparedVisibilityArguments, deferDraws: true);
    }

    internal void CompleteDeferredVisibilityDraws()
    {
        _pendingVisibilityBatchCount = 0;
        _pendingDirectDrawCount = 0;
        _preparedVisibilityArguments = RhiBufferHandle.Invalid;
    }

    private static int GetViewSlot(uint viewBit)
    {
        int slot = viewBit == 0 ? 0 : BitOperations.TrailingZeroCount(viewBit);
        return Math.Clamp(slot, 0, RenderScene.MaxViews - 1);
    }

    internal void BuildSceneDepthPyramid(
        IRhiCommandList cmd,
        RhiTextureHandle depth,
        uint width,
        uint height,
        RenderScene scene,
        bool useCustomMainOverride)
    {
        if (!useCustomMainOverride && HasPotentialGpuVisibilityDraws(scene))
        {
            _gpuVisibility.BuildDepthPyramid(cmd, depth, width, height);
        }
    }

    private bool HasPotentialGpuVisibilityDraws(RenderScene scene)
    {
        if (!_gpuVisibility.IsEnabled || ShaderLibrary is null ||
            !_frameUploader.HasPotentialGpuVisibilityDraws)
        {
            return false;
        }

        bool hasEligibleView = scene.ViewCount == 0;
        for (int viewIndex = 0; !hasEligibleView && viewIndex < scene.ViewCount; viewIndex++)
        {
            ref readonly RenderView view = ref scene.Views[viewIndex];
            hasEligibleView = (view.Flags & RenderViewFlags.ObliqueProjection) == 0 &&
                view.ViewProj == scene.Camera.ViewProjectionMatrix;
        }
        if (!hasEligibleView)
        {
            return false;
        }
        return true;
    }

    internal int GpuHiZDispatchesLastFrame => _gpuVisibility.HiZDispatchesLastFrame;
    internal int GpuIndirectDrawsLastFrame => _gpuVisibility.IndirectDrawsLastFrame;
    internal int GpuVisibleObjectsLastFrame => _gpuVisibility.VisibleObjectsLastFrame;
    internal int GpuVisibilityCandidatesLastFrame => _gpuVisibility.CandidatesLastFrame;
    internal bool ShouldPrepareGpuVisibility => _gpuVisibility.HasDepthPyramid;
    internal void CompleteGpuVisibilityReadback(int slot) => _gpuVisibility.CompleteReadback(slot);
    internal void FinalizeGpuVisibilityReadback(IRhiCommandList cmd) => _gpuVisibility.FinalizeReadback(cmd);

    public void Dispose() => _gpuVisibility.Dispose();


    internal int BeginView(bool useGpuVisibility, bool deferDraws)
    {
        int pendingVisibilityStart = _pendingVisibilityBatchCount;
        if (useGpuVisibility)
        {
            _gpuVisibility.BeginViewQueue();
            if (!deferDraws)
            {
                _pendingVisibilityBatchCount = 0;
                pendingVisibilityStart = 0;
            }
        }
        return pendingVisibilityStart;
    }

    internal void SaveView(uint viewBit, ulong viewCbOffset)
    {
        int viewSlot = GetViewSlot(viewBit);
        _preparedViewCbOffsets[viewSlot] = viewCbOffset;
        _preparedViewLightingOffsets[viewSlot] = _frameUploader.LightingConstantBufferOffset;
    }

    internal void StoreBounds(uint index, Vector4 bounds) => _batchBoundsScratch[index] = GpuVisibilityBounds(bounds);

    internal void QueueDirect(in PendingDirectDraw draw)
    {
        if (_pendingDirectDrawCount < _pendingDirectDraws.Length)
        {
            _pendingDirectDraws[_pendingDirectDrawCount++] = draw;
        }
    }

    internal void DispatchVisibility(RenderGraphContext ctx, in RenderView view, uint viewBit,
        int pendingVisibilityStart, bool deferDraws, RhiBufferHandle frameCb, ulong viewCbOffset,
        RhiBufferHandle lightingCb, RhiBufferHandle objectBuf)
    {
        var cmd = ctx.CommandList;
        bool indirectReady = _gpuVisibility.DispatchQueuedDraws(
            cmd, in view, in ctx.Scene.Camera, ctx.RenderWidth, ctx.RenderHeight, 0.02f,
            out var arguments);
        if (indirectReady)
        {
            _preparedVisibilityArguments = arguments;
        }
        for (int i = pendingVisibilityStart; i < _pendingVisibilityBatchCount; i++)
        {
            _pendingVisibilityBatches[i].IndirectReady = indirectReady;
        }
        if (!deferDraws)
        {
            FlushQueuedVisibilityBatches(cmd, frameCb, viewCbOffset,
                _frameUploader.LightingConstantBufferOffset, lightingCb, objectBuf, viewBit, ctx,
                _preparedVisibilityArguments, deferDraws);
        }
    }

    internal ReadOnlySpan<Vector4> GetBatchBounds(int count) =>
        _gpuVisibility.IsEnabled ? _batchBoundsScratch.AsSpan(0, count) : ReadOnlySpan<Vector4>.Empty;

    internal void FlushViewBatch(
        IRhiCommandList cmd,
        RhiBufferHandle frameCb,
        ulong viewCbOffset,
        RhiBufferHandle lightingCb,
        RhiBufferHandle objectBuf,
        bool shadowOnly,
        ref RhiPipelineHandle activePipeline,
        ref bool graphicsRootBound,
        RhiPipelineHandle pipeline,
        bool hasStencil,
        byte stencilRef,
        MaterialInstance matInst,
        GpuMeshRecord gpuMesh,
        uint indexStart,
        uint indexCount,
        uint startObjectIndex,
        uint instanceCount,
        ReadOnlySpan<Vector4> bounds,
        in RenderView view,
        RenderGraphContext ctx,
        bool useGpuVisibility,
        uint viewBit,
        bool deferDraws)
    {
        if (deferDraws)
        {
            if (useGpuVisibility && _pendingVisibilityBatchCount < _pendingVisibilityBatches.Length &&
                _gpuVisibility.TryQueueDraws(bounds, indexStart, indexCount, startObjectIndex,
                    out uint preparedBatchIndex, out uint preparedRemapOffset))
            {
                _pendingVisibilityBatches[_pendingVisibilityBatchCount++] = new PendingVisibilityBatch
                {
                    Pipeline = pipeline,
                    Material = matInst,
                    Mesh = gpuMesh,
                    IndexStart = indexStart,
                    IndexCount = indexCount,
                    ObjectIndex = startObjectIndex,
                    InstanceCount = instanceCount,
                    ArgumentOffset = preparedBatchIndex * (uint)System.Runtime.CompilerServices.Unsafe.SizeOf<RhiDrawIndexedIndirectArgs>(),
                    RemapOffset = preparedRemapOffset,
                    ViewBit = viewBit,
                    HasStencil = hasStencil,
                    StencilRef = stencilRef
                };
                return;
            }

            QueueDeferredDirectBatch(
                matInst, gpuMesh, pipeline, indexStart, indexCount, startObjectIndex,
                instanceCount, viewBit, hasStencil, stencilRef, shadowOnly);
            return;
        }

        if (useGpuVisibility &&
            _gpuVisibility.TryQueueDraws(bounds, indexStart, indexCount, startObjectIndex,
                out uint batchIndex, out uint remapOffset))
        {
            if (_pendingVisibilityBatchCount < _pendingVisibilityBatches.Length)
            {
                _pendingVisibilityBatches[_pendingVisibilityBatchCount++] = new PendingVisibilityBatch
                {
                    Pipeline = pipeline,
                    Material = matInst,
                    Mesh = gpuMesh,
                    IndexStart = indexStart,
                    IndexCount = indexCount,
                    ObjectIndex = startObjectIndex,
                    InstanceCount = instanceCount,
                    ArgumentOffset = batchIndex * (uint)System.Runtime.CompilerServices.Unsafe.SizeOf<RhiDrawIndexedIndirectArgs>(),
                    RemapOffset = remapOffset,
                    ViewBit = viewBit,
                    HasStencil = hasStencil,
                    StencilRef = stencilRef
                };
                return;
            }
        }

        DrawViewBatch(cmd, frameCb, viewCbOffset, lightingCb, objectBuf, shadowOnly,
            ref activePipeline, ref graphicsRootBound, pipeline, hasStencil, stencilRef, matInst,
            gpuMesh, indexStart, indexCount, startObjectIndex, instanceCount);
    }

    private void QueueDeferredDirectBatch(
        MaterialInstance material,
        GpuMeshRecord mesh,
        RhiPipelineHandle pipeline,
        uint indexStart,
        uint indexCount,
        uint objectIndex,
        uint instanceCount,
        uint viewBit,
        bool hasStencil,
        byte stencilRef,
        bool shadowOnly)
    {
        if (_pendingDirectDrawCount < _pendingDirectDraws.Length)
        {
            _pendingDirectDraws[_pendingDirectDrawCount++] = new PendingDirectDraw
            {
                Material = material,
                Draw = new DrawGpuParams
                {
                    DrawFlags = material.DrawFlags,
                    MorphTargetCount = mesh.MorphTargetCount,
                    MorphVertexCount = mesh.MorphVertexCount,
                    ObjectIndex = objectIndex
                },
                Mesh = mesh,
                Pipeline = pipeline,
                BoundTexture = material.BaseColorTexture,
                IndexStart = indexStart,
                IndexCount = indexCount,
                InstanceCount = instanceCount,
                ViewBit = viewBit,
                HasStencil = hasStencil,
                StencilRef = stencilRef,
                ShadowOnly = shadowOnly
            };
        }
    }

    private void DrawViewBatch(
        IRhiCommandList cmd,
        RhiBufferHandle frameCb,
        ulong viewCbOffset,
        RhiBufferHandle lightingCb,
        RhiBufferHandle objectBuf,
        bool shadowOnly,
        ref RhiPipelineHandle activePipeline,
        ref bool graphicsRootBound,
        RhiPipelineHandle pipeline,
        bool hasStencil,
        byte stencilRef,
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

        if (hasStencil)
        {
            cmd.SetStencilReference(stencilRef);
        }

        if (ShaderLibrary is not null && pipeline != activePipeline)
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
        if (!shadowOnly || matInst.Template.Shader.HasCoverage)
        {
            DrawBatchEncoder.BindMaterialTextures(cmd, matInst);
        }
        else if ((matInst.Features & ShaderFeatureFlags.AlphaTest) != 0)
        {
            cmd.SetTexture(0, matInst.BaseColorTexture);
        }

        _encoder.BindSkinningAndGeometryAndDraw(
            cmd, in gpuMesh, boneByteOffset: 0, bindSmoothedNormals: true, indexStart, indexCount, instanceCount);
        _encoder.RecordDrawCall();
    }

    private void FlushQueuedVisibilityBatches(
        IRhiCommandList cmd,
        RhiBufferHandle frameCb,
        ulong viewCbOffset,
        ulong lightingCbOffset,
        RhiBufferHandle lightingCb,
        RhiBufferHandle objectBuf,
        uint viewBit,
        RenderGraphContext ctx,
        RhiBufferHandle args,
        bool deferDraws)
    {
        if (_pendingVisibilityBatchCount == 0)
        {
            return;
        }

        bool hasIndirect = false;
        for (int i = 0; i < _pendingVisibilityBatchCount; i++)
        {
            if (_pendingVisibilityBatches[i].ViewBit == viewBit && _pendingVisibilityBatches[i].IndirectReady)
            {
                hasIndirect = true;
                break;
            }
        }
        if (!deferDraws && hasIndirect)
        {
            ctx.Renderer.Draws.RebindMainRenderTargets(cmd);
        }

        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;
        for (int i = 0; i < _pendingVisibilityBatchCount; i++)
        {
            ref readonly var batch = ref _pendingVisibilityBatches[i];
            if (batch.ViewBit != viewBit)
            {
                continue;
            }
            bool useIndirect = batch.IndirectReady;
            if (!_encoder.TryConsumeDrawSlot())
            {
                continue;
            }

            if (batch.HasStencil)
            {
                cmd.SetStencilReference(batch.StencilRef);
            }

            if (batch.Pipeline != activePipeline)
            {
                cmd.SetPipeline(batch.Pipeline);
                activePipeline = batch.Pipeline;
                cmd.SetConstantBuffer(1, frameCb, viewCbOffset);
                cmd.SetConstantBuffer(RootSlots.LightingCb, lightingCb, lightingCbOffset);
                cmd.SetShaderResourceBuffer(RootSlots.ObjectData, objectBuf);
            }

            _encoder.WriteDrawConstants(cmd, new DrawConstantBlock
            {
                Material = batch.Material.Params,
                Draw = new DrawGpuParams
                {
                    BoneCount = 0u,
                    DrawFlags = batch.Material.DrawFlags |
                        (useIndirect ? Aibou.Rendering.Shaders.Modules.BindingsModule.VisibilityRemapDrawFlag : 0u),
                    Reserved = useIndirect ? _gpuVisibility.VisibleObjectIndicesBindlessIndex : 0u,
                    MorphTargetCount = batch.Mesh.MorphTargetCount,
                    MorphVertexCount = batch.Mesh.MorphVertexCount,
                    ObjectIndex = useIndirect ? batch.RemapOffset : batch.ObjectIndex
                }
            });
            DrawBatchEncoder.BindMaterialTextures(cmd, batch.Material);
            if (useIndirect)
            {
                _encoder.BindSkinningAndGeometry(cmd, in batch.Mesh, boneByteOffset: 0, bindSmoothedNormals: true);
                cmd.DrawIndexedIndirect(args, 1, batch.ArgumentOffset);
                _gpuVisibility.RecordIndirectDraw();
            }
            else
            {
                _encoder.BindSkinningAndGeometryAndDraw(
                    cmd, in batch.Mesh, boneByteOffset: 0, bindSmoothedNormals: true,
                    batch.IndexStart, batch.IndexCount, batch.InstanceCount);
            }
            _encoder.RecordDrawCall();
        }

        if (!deferDraws)
        {
            _pendingVisibilityBatchCount = 0;
        }
    }

    private static Vector4 GpuVisibilityBounds(Vector4 bounds)
    {
        if (bounds.W <= 0f || !float.IsFinite(bounds.X) || !float.IsFinite(bounds.Y) || !float.IsFinite(bounds.Z))
        {
            bounds.W = -1f;
        }
        return bounds;
    }
}
