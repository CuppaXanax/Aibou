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

/// <summary>
/// Dispatches opaque forward/depth/hair views, hull outlines, and back-to-front sorted transparent geometry passes.
/// </summary>
internal sealed class GeometryPassDispatcher : IDisposable
{
    private readonly RendererSubsystem _renderer;
    private readonly RendererOptions _options;
    private readonly IContentManager? _content;
    private readonly FrameObjectUploader _frameUploader;
    private readonly DrawBatchEncoder _encoder;
    private readonly TransparentDrawSortKey[] _transparentSortScratch;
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

    private struct PendingDirectDraw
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

    private MaterialRegistry? MaterialRegistry => _renderer.Materials;
    private ShaderLibrary? ShaderLibrary => _renderer.ShaderLibrary;

    internal GeometryPassDispatcher(
        RendererSubsystem renderer,
        RendererOptions options,
        IContentManager? content,
        FrameObjectUploader frameUploader,
        DrawBatchEncoder encoder)
    {
        _renderer = renderer;
        _options = options;
        _content = content;
        _frameUploader = frameUploader;
        _encoder = encoder;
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
        _transparentSortScratch = new TransparentDrawSortKey[options.UseDefault3DPasses
            ? System.Math.Max(64, options.MaxSceneInstances)
            : 1];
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
            // TODO: Re-measure early Hi-Z against depth-only on both APIs. Before rescheduling,
            // pyramid and cull overhead outweighed the 107-to-86 draw reduction at 1080p.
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
            if (inst.DrawDomain != default || matInst.RenderState.BlendMode != RhiBlendMode.Opaque)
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
            if (mat.RenderState.BlendMode == RhiBlendMode.Opaque && mat.Params.Npr.W > 0.0001f)
            {
                return true;
            }
        }
        return false;
    }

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
            _gpuVisibility.HasDepthPyramid &&
            (view.Flags & RenderViewFlags.ObliqueProjection) == 0 &&
            view.ViewProj == ctx.Scene.Camera.ViewProjectionMatrix;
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
            int viewSlot = GetViewSlot(viewBit);
            _preparedViewCbOffsets[viewSlot] = viewCbOffset;
            _preparedViewLightingOffsets[viewSlot] = _frameUploader.LightingConstantBufferOffset;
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
            if (!canUseGpuVisibilityBounds && !DrawBatchEncoder.IntersectsMesh(in frustum, mesh, in inst, matInst))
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

            bool canBatch = _frameUploader.GetStagedStaticGroup(s) <= 1
                && matInst is not null
                && !preSkinned
                && boneCount == 0
                && activeMorphCount == 0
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
                        _batchBoundsScratch[batchCount] = GetWorldBounds(mesh, in inst, matInst);
                    }
                    batchCount++;
                    continue;
                }

                if (hasPendingBatch)
                {
                    FlushViewBatch(cmd, frameCb, viewCbOffset, lightingCb, objectBuf, shadowOnly,
                        ref activePipeline, ref graphicsRootBound,
                        batchPipeline, batchHasStencil, batchStencilRef, batchMatInst!, batchGpuMesh,
                        batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount,
                        GetBatchBounds(batchSupportsGpuVisibility ? (int)batchCount : 0), in view, ctx,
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
                    _batchBoundsScratch[0] = GetWorldBounds(mesh, in inst, matInst);
                }
                batchHasStencil = hasStencil;
                batchStencilRef = stencilRef;
                continue;
            }

            if (hasPendingBatch)
            {
                FlushViewBatch(cmd, frameCb, viewCbOffset, lightingCb, objectBuf, shadowOnly,
                    ref activePipeline, ref graphicsRootBound,
                    batchPipeline, batchHasStencil, batchStencilRef, batchMatInst!, batchGpuMesh,
                    batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount,
                    GetBatchBounds(batchSupportsGpuVisibility ? (int)batchCount : 0), in view, ctx,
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

                if (_pendingDirectDrawCount < _pendingDirectDraws.Length)
                {
                    _pendingDirectDraws[_pendingDirectDrawCount++] = new PendingDirectDraw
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
                    };
                }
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
            FlushViewBatch(cmd, frameCb, viewCbOffset, lightingCb, objectBuf, shadowOnly,
                ref activePipeline, ref graphicsRootBound,
                batchPipeline, batchHasStencil, batchStencilRef, batchMatInst!, batchGpuMesh,
                batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount,
                GetBatchBounds(batchSupportsGpuVisibility ? (int)batchCount : 0), in view, ctx,
                batchSupportsGpuVisibility, viewBit, deferDraws);
        }

        if (useGpuVisibility)
        {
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
                if (!DrawBatchEncoder.IntersectsMesh(in frustum, mesh, in inst, mat))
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
            if (!DrawBatchEncoder.IntersectsMesh(in frustum, mesh, in inst, matInst))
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
        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;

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

            ShaderFeatureFlags drawFlags = ShaderFeatureFlags.None;
            if (boneCount > 0)
            {
                drawFlags |= ShaderFeatureFlags.Skinned;
            }

            if (gpuMesh.MorphTargetCount > 0)
            {
                drawFlags |= ShaderFeatureFlags.Morph;
            }

            var state = inst.DrawDomain != default
                ? RenderStateKey.Create(RhiCullMode.None,
                    matInst.RenderState.BlendMode == RhiBlendMode.Additive ? RhiBlendMode.Additive : RhiBlendMode.AlphaBlend,
                    RhiDepthMode.ReadOnlyLessEqual, useStencil ? RenderStateKey.StencilPresetTestEqual : RenderStateKey.StencilPresetDisabled)
                : useStencil
                ? RenderStateKey.Create(
                    matInst.RenderState.CullMode,
                    matInst.RenderState.BlendMode,
                    RhiDepthMode.ReadOnlyLessEqual,
                    RenderStateKey.StencilPresetTestEqual,
                    colorWrite: true,
                    topology: matInst.RenderState.Topology)
                : matInst.RenderState.StencilPreset == RenderStateKey.StencilPresetDisabled
                    ? RenderStateKey.Create(
                        matInst.RenderState.CullMode,
                        matInst.RenderState.BlendMode,
                        RhiDepthMode.ReadOnlyLessEqual,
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

    private float GetProjectedSphereRadiusPixels(
        AibouMesh mesh,
        in RenderInstance inst,
        in RenderView view,
        MaterialInstance? material)
    {
        float localRadius = DrawBatchEncoder.GetExpandedLocalBoundsRadius(mesh, in inst, material);
        if (localRadius <= 0f)
        {
            return float.PositiveInfinity;
        }

        float projM22 = MathF.Abs(view.Proj.M22);
        if (projM22 <= 1e-6f)
        {
            return float.PositiveInfinity;
        }

        float scale = DrawBatchEncoder.RequiresVertexModifier(material)
            ? DrawBatchEncoder.GetConservativeWorldScale(in inst.WorldMatrix)
            : DrawBatchEncoder.GetWorldScale(in inst.WorldMatrix);
        float radius = localRadius * scale;

        float viewportHeight = view.Viewport.Height > 0f ? view.Viewport.Height : _options.RenderHeight;
        bool isOrtho = MathF.Abs(view.Proj.M44 - 1f) < 1e-4f && MathF.Abs(view.Proj.M34) < 1e-4f;
        if (isOrtho)
        {
            return radius * projM22 * viewportHeight * 0.5f;
        }

        Vector3 center = Vector3.Transform(mesh.Bounds.Center, inst.WorldMatrix);
        Vector3 viewCenter = Vector3.Transform(center, view.View);
        float depth = MathF.Abs(viewCenter.Z) - radius;
        if (depth <= 1e-4f)
        {
            return float.PositiveInfinity;
        }

        return radius * projM22 * viewportHeight / (2f * depth);
    }

    private ReadOnlySpan<Vector4> GetBatchBounds(int count) =>
        _gpuVisibility.IsEnabled ? _batchBoundsScratch.AsSpan(0, count) : ReadOnlySpan<Vector4>.Empty;

    private void FlushViewBatch(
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
        if (!shadowOnly)
        {
            DrawBatchEncoder.BindMaterialTextures(cmd, matInst);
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

    private static Vector4 GetWorldBounds(AibouMesh mesh, in RenderInstance instance, MaterialInstance? material)
    {
        Vector3 center = Vector3.Transform(mesh.Bounds.Center, instance.WorldMatrix);
        if (instance.Deformation.IsValid || mesh.MorphTargets.Length > 0 ||
            DrawBatchEncoder.RequiresVertexModifier(material))
        {
            return new Vector4(center, -1f);
        }

        float localRadius = DrawBatchEncoder.GetExpandedLocalBoundsRadius(mesh, in instance, material);
        float worldScale = DrawBatchEncoder.RequiresVertexModifier(material)
            ? DrawBatchEncoder.GetConservativeWorldScale(in instance.WorldMatrix)
            : DrawBatchEncoder.GetWorldScale(in instance.WorldMatrix);
        float radius = localRadius * worldScale +
            (material is not null ? material.Params.Npr.W * worldScale : 0f);
        return float.IsFinite(radius) && radius > 0f && float.IsFinite(center.X) &&
            float.IsFinite(center.Y) && float.IsFinite(center.Z)
            ? new Vector4(center, radius)
            : new Vector4(center, -1f);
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
            if ((!opaqueOnly || mat.RenderState.BlendMode == RhiBlendMode.Opaque) &&
                (mat.DrawFlags & (uint)flag) != 0)
            {
                return true;
            }
        }
        return false;
    }

    private bool ShouldUseClusteredForView(RenderGraphContext ctx, in RenderView view) =>
        _options.EnableClusteredLighting &&
        _frameUploader.ClusteredLightingReady &&
        (view.Flags & RenderViewFlags.ObliqueProjection) == 0 &&
        view.ViewProj == ctx.Scene.Camera.ViewProjectionMatrix;

}
