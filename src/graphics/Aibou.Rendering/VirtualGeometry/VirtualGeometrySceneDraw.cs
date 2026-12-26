using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.VirtualGeometry;
using Aibou.Core.Deformation;
using Aibou.Core.Math;
using Aibou.Rendering.Dispatch;
using Aibou.Rendering.Materials;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.Materials;

namespace Aibou.Rendering.VirtualGeometry;

internal sealed class VirtualGeometrySceneDraw : IDisposable
{
    private const int FrameSlots = RendererResourceSet.FrameSlotCount;
    private const ulong MaxVertexBufferBytes = 128UL * 1024 * 1024;
    private const ulong MaxStorageBufferBytes = 128UL * 1024 * 1024;
    private readonly RendererSubsystem _renderer;
    private readonly IRhiDevice _device;
    private readonly IContentManager? _content;
    private readonly IDeformationProvider? _deformationProvider;
    private readonly FrameObjectUploader _frameUploader;
    private readonly DrawBatchEncoder _encoder;
    private readonly Dictionary<VirtualGeometryPagePool, ResidentBuffers> _residentBuffers = new();
    private readonly List<VirtualGeometryPagePool> _retiredPools = [];
    private readonly List<VirtualGeometryPagePool> _framePools = [];
    private BoundingSphere[] _bestClusterBoundsScratch = [];
    private BoundingSphere[] _candidateClusterBoundsScratch = [];
    private BoundingSphere[] _drawClusterBoundsScratch = [];
    private ulong _statsFrame = ulong.MaxValue;
    private ulong _streamingFrame = ulong.MaxValue;

    internal int UploadedBytesLastFrame { get; private set; }

    internal VirtualGeometrySceneDraw(
        RendererSubsystem renderer,
        IRhiDevice device,
        IContentManager? content,
        IDeformationProvider? deformationProvider,
        FrameObjectUploader frameUploader,
        DrawBatchEncoder encoder)
    {
        _renderer = renderer;
        _device = device;
        _content = content;
        _deformationProvider = deformationProvider;
        _frameUploader = frameUploader;
        _encoder = encoder;
    }

    internal void BeginFrame(RenderScene scene, ulong frameIndex)
    {
        ResetFrameStats(frameIndex);
        if (_streamingFrame == frameIndex)
        {
            return;
        }
        _streamingFrame = frameIndex;

        Span<VirtualGeometrySceneInstance> instances = scene.GetVirtualGeometryInstancesSpan();
        CleanupUnusedPools(instances, frameIndex);
        _framePools.Clear();
        for (int i = 0; i < instances.Length; i++)
        {
            ref readonly VirtualGeometrySceneInstance instance = ref instances[i];
            if (!instance.Active || _framePools.Contains(instance.PagePool))
            {
                continue;
            }
            _framePools.Add(instance.PagePool);
        }

        foreach (VirtualGeometryPagePool pool in _framePools)
        {
            UpdatePoolStreaming(scene, instances, pool);
        }
    }

    internal void DrawView(
        RenderGraphContext ctx,
        in RenderView view,
        uint viewBit,
        bool shadowOnly,
        bool depthPrePass = false)
    {
        ResetFrameStats(ctx.FrameIndex);
        if (_content is null || _renderer.Materials is null || _renderer.ShaderLibrary is null)
        {
            return;
        }

        var instances = ctx.Scene.GetVirtualGeometryInstancesSpan();
        if (instances.Length == 0)
        {
            return;
        }

        Matrix4x4 cullingViewProj = view.UnjitteredViewProj != default ? view.UnjitteredViewProj : view.ViewProj;
        FrustumPlanes frustum = FrustumPlanes.FromViewProjection(in cullingViewProj, view.CullingJitterMarginNdc);
        int stableSlot = ctx.ViewIndex >= 0
            ? FrameObjectUploader.GetViewConstantSlot(
                ctx.ViewIndex, shadowOnly ? 1 : depthPrePass ? 2 : 0, BitOperations.TrailingZeroCount(viewBit))
            : -1;
        var time = new Vector4(
            shadowOnly ? 0f : _renderer.LightingBuilder.LocalLightCount,
            (view.Flags & RenderViewFlags.NoMotionVectors) != 0 ? 1f : 0f,
            (float)ctx.TotalTimeSeconds,
            !shadowOnly && _frameUploader.ClusteredLightingReady ? 1f : 0f);
        var viewConstants = _frameUploader.BuildViewConstants(
            Matrix4x4.Transpose(view.ViewProj),
            Matrix4x4.Transpose(view.PrevViewProj),
            Matrix4x4.Transpose(ctx.Scene.SunLight.LightViewProjection),
            view.Position,
            in ctx.Scene.SunLight,
            time,
            view.Viewport,
            ctx.RenderWidth,
            ctx.RenderHeight);
        ulong viewOffset = _frameUploader.UploadViewConstants(viewConstants, stableSlot);
        var cmd = ctx.CommandList;
        cmd.SetConstantBuffer(1, _frameUploader.CurrentFrameCb, viewOffset);
        cmd.SetConstantBuffer(RootSlots.LightingCb, _frameUploader.LightingConstantBuffer,
            _frameUploader.LightingConstantBufferOffset);
        cmd.SetShaderResourceBuffer(RootSlots.ObjectData, _frameUploader.CurrentObjectBuffer);

        UpdateViewCutsForPools(ctx, instances, view);
        for (int i = 0; i < instances.Length; i++)
        {
            ref readonly VirtualGeometrySceneInstance instance = ref instances[i];
            if (!instance.Active || (instance.ViewMask & viewBit) == 0 ||
                (view.CullMask != 0 && (instance.ViewMask & view.CullMask) == 0) ||
                (ctx.CullMask != 0 && (instance.ViewMask & ctx.CullMask) == 0))
            {
                continue;
            }

            ResidentBuffers buffers = GetBuffers(instance.Mesh, instance.PagePool, ctx.FrameIndex);
            if (!TryResolveMaterial(instance.Material, out MaterialInstance? material) ||
                material is null || material.RenderState.BlendMode != RhiBlendMode.Opaque)
            {
                continue;
            }

            bool hasDeformedBounds = TryPopulateDeformedClusterBounds(
                in instance, ref _drawClusterBoundsScratch, out _, out BoundingSphere deformedBounds);
            bool visible = hasDeformedBounds
                ? IntersectsSphere(deformedBounds, instance.WorldMatrix, in frustum)
                : IntersectsBounds(instance.Mesh.Bounds, instance.WorldMatrix, in frustum);
            if (!visible)
            {
                continue;
            }

            int frameSlot = (int)(ctx.FrameIndex % FrameSlots);
            UploadedBytesLastFrame += buffers.UploadResidentPages(frameSlot);
            DrawSelectedClusters(ctx, instance, material, buffers, in frustum, frameSlot,
                hasDeformedBounds, depthPrePass, shadowOnly);
        }
    }

    internal void DrawShadowFrustum(
        RenderGraphContext ctx,
        IRhiCommandList cmd,
        in FrustumPlanes frustum)
    {
        ResetFrameStats(ctx.FrameIndex);
        if (_content is null || _renderer.Materials is null || _renderer.ShaderLibrary is null)
        {
            return;
        }
        var instances = ctx.Scene.GetVirtualGeometryInstancesSpan();
        if (instances.Length == 0)
        {
            return;
        }

        RenderView view = RenderView.FromCamera(in ctx.Scene.Camera);
        UpdateViewCutsForPools(ctx, instances, view);
        for (int i = 0; i < instances.Length; i++)
        {
            ref readonly VirtualGeometrySceneInstance instance = ref instances[i];
            if (!instance.Active ||
                !TryResolveMaterial(instance.Material, out MaterialInstance? material) ||
                material is null || material.RenderState.BlendMode != RhiBlendMode.Opaque)
            {
                continue;
            }

            bool hasDeformedBounds = TryPopulateDeformedClusterBounds(
                in instance, ref _drawClusterBoundsScratch, out _, out BoundingSphere deformedBounds);
            bool visible = hasDeformedBounds
                ? IntersectsSphere(deformedBounds, instance.WorldMatrix, in frustum)
                : IntersectsBounds(instance.Mesh.Bounds, instance.WorldMatrix, in frustum);
            if (!visible)
            {
                continue;
            }

            ResidentBuffers buffers = GetBuffers(instance.Mesh, instance.PagePool, ctx.FrameIndex);
            int frameSlot = (int)(ctx.FrameIndex % FrameSlots);
            UploadedBytesLastFrame += buffers.UploadResidentPages(frameSlot);
            DrawSelectedClusters(ctx, instance, material, buffers, in frustum, frameSlot,
                hasDeformedBounds, depthPrePass: false, shadowOnly: true);
        }
    }

    private bool TryResolveMaterial(AssetHandle<AibouMaterial> handle, out MaterialInstance? material)
    {
        material = null;
        if (!_content!.TryGetMaterial(handle, out var asset) || asset is null)
        {
            return false;
        }
        material = _renderer.Materials!.Resolve(handle, asset);
        return material is not null;
    }

    private void UpdatePoolStreaming(
        RenderScene scene,
        Span<VirtualGeometrySceneInstance> instances,
        VirtualGeometryPagePool pagePool)
    {
        float bestError = -1f;
        Vector3 bestCamera = scene.Camera.Position;
        float bestProjScale = 1f;
        bool bestOrthographic = scene.Camera.ProjectionType == CameraProjectionType.Orthographic;
        float errorThreshold = float.PositiveInfinity;
        int bestClusterCount = 0;

        ConsiderStreamingView(instances, pagePool, scene.Camera.Position,
            scene.Camera.ProjectionMatrix.M22, checked((int)scene.Camera.ViewportHeight),
            bestOrthographic, ref errorThreshold, ref bestError, ref bestCamera,
            ref bestProjScale, ref bestOrthographic, ref bestClusterCount);

        for (int viewIndex = 0; viewIndex < scene.ViewCount; viewIndex++)
        {
            ref readonly RenderView view = ref scene.Views[viewIndex];
            bool orthographic = IsOrthographicProjection(view.Proj);
            int height = ViewHeight(view.Viewport.Height, scene.Camera.ViewportHeight);
            ConsiderStreamingView(instances, pagePool, view.Position, view.Proj.M22, height,
                orthographic, ref errorThreshold, ref bestError, ref bestCamera,
                ref bestProjScale, ref bestOrthographic, ref bestClusterCount);
        }

        for (int viewIndex = 0; viewIndex < _renderer.ScreenViews.Count; viewIndex++)
        {
            ScreenView view = _renderer.ScreenViews[viewIndex];
            if (!view.Enabled)
            {
                continue;
            }
            CameraState camera = view.Camera;
            ConsiderStreamingView(instances, pagePool, camera.Position, camera.ProjectionMatrix.M22,
                checked((int)camera.ViewportHeight), camera.ProjectionType == CameraProjectionType.Orthographic,
                ref errorThreshold, ref bestError, ref bestCamera,
                ref bestProjScale, ref bestOrthographic, ref bestClusterCount);
        }

        ReadOnlySpan<BoundingSphere> boundsOverride = bestClusterCount > 0
            ? _bestClusterBoundsScratch.AsSpan(0, bestClusterCount)
            : default;
        pagePool.UpdateStreaming(bestCamera,
            float.IsFinite(errorThreshold) ? errorThreshold : 1.5f,
            bestProjScale, bestOrthographic, clusterBoundsOverride: boundsOverride);
    }

    private void UpdateViewCutsForPools(
        RenderGraphContext ctx,
        Span<VirtualGeometrySceneInstance> instances,
        in RenderView view)
    {
        for (int i = 0; i < instances.Length; i++)
        {
            ref readonly var instance = ref instances[i];
            if (!instance.Active)
            {
                continue;
            }
            bool alreadyUpdated = false;
            for (int previous = 0; previous < i; previous++)
            {
                if (instances[previous].Active && ReferenceEquals(instances[previous].PagePool, instance.PagePool))
                {
                    alreadyUpdated = true;
                    break;
                }
            }
            if (alreadyUpdated)
            {
                continue;
            }

            float projScaleY = MathF.Abs(view.Proj.M22) * ctx.RenderHeight * 0.5f;
            bool orthographic = IsOrthographicProjection(view.Proj);
            float bestError = -1f;
            Vector3 bestCamera = ctx.Scene.Camera.Position;
            float bestProjScale = projScaleY;
            float errorThreshold = float.PositiveInfinity;
            int bestClusterCount = 0;
            for (int candidateIndex = i; candidateIndex < instances.Length; candidateIndex++)
            {
                ref readonly var candidate = ref instances[candidateIndex];
                if (!candidate.Active || !ReferenceEquals(candidate.PagePool, instance.PagePool))
                {
                    continue;
                }
                errorThreshold = MathF.Min(errorThreshold, candidate.ErrorThresholdPixels);
                if (!Matrix4x4.Invert(candidate.WorldMatrix, out Matrix4x4 inverse))
                {
                    continue;
                }
                Vector3 localCamera = Vector3.Transform(view.Position, inverse);
                float scale = ClusterDeformationBounds.MaximumStretch(candidate.WorldMatrix);
                bool deformed = TryPopulateDeformedClusterBounds(
                    in candidate, ref _candidateClusterBoundsScratch, out float boneScale, out _);
                float projectedScale = (orthographic ? projScaleY * scale : projScaleY) * boneScale;
                ReadOnlySpan<VirtualClusterNode> clusters = candidate.Mesh.Clusters;
                bool improved = false;
                for (int c = 0; c < clusters.Length; c++)
                {
                    ref readonly var cluster = ref clusters[c];
                    Vector3 center = deformed ? _candidateClusterBoundsScratch[c].Center : cluster.BoundsCenter;
                    float radius = deformed ? _candidateClusterBoundsScratch[c].Radius : cluster.BoundsRadius;
                    float distance = orthographic ? 1f : MathF.Max(
                        0.25f, Vector3.Distance(localCamera, center) - radius);
                    float error = cluster.SelfError * projectedScale / distance;
                    if (error > bestError)
                    {
                        bestError = error;
                        bestCamera = localCamera;
                        bestProjScale = projectedScale;
                        improved = true;
                    }
                }
                if (improved)
                {
                    if (deformed)
                    {
                        EnsureScratchLength(ref _bestClusterBoundsScratch, clusters.Length);
                        _candidateClusterBoundsScratch.AsSpan(0, clusters.Length)
                            .CopyTo(_bestClusterBoundsScratch.AsSpan(0, clusters.Length));
                        bestClusterCount = clusters.Length;
                    }
                    else
                    {
                        bestClusterCount = 0;
                    }
                }
            }
            ReadOnlySpan<BoundingSphere> boundsOverride = bestClusterCount > 0
                ? _bestClusterBoundsScratch.AsSpan(0, bestClusterCount)
                : default;
            instance.PagePool.SelectView(bestCamera,
                float.IsFinite(errorThreshold) ? errorThreshold : 1.5f,
                bestProjScale, orthographic, boundsOverride);
        }
    }

    private void ConsiderStreamingView(
        Span<VirtualGeometrySceneInstance> instances,
        VirtualGeometryPagePool pagePool,
        Vector3 viewPosition,
        float projM22,
        int renderHeight,
        bool orthographic,
        ref float errorThreshold,
        ref float bestError,
        ref Vector3 bestCamera,
        ref float bestProjScale,
        ref bool bestOrthographic,
        ref int bestClusterCount)
    {
        float projScaleY = MathF.Abs(projM22) * renderHeight * 0.5f;
        for (int i = 0; i < instances.Length; i++)
        {
            ref readonly VirtualGeometrySceneInstance candidate = ref instances[i];
            if (!candidate.Active || !ReferenceEquals(candidate.PagePool, pagePool))
            {
                continue;
            }
            errorThreshold = MathF.Min(errorThreshold, candidate.ErrorThresholdPixels);
            if (!Matrix4x4.Invert(candidate.WorldMatrix, out Matrix4x4 inverse))
            {
                continue;
            }
            Vector3 localCamera = Vector3.Transform(viewPosition, inverse);
            float scale = ClusterDeformationBounds.MaximumStretch(candidate.WorldMatrix);
            bool deformed = TryPopulateDeformedClusterBounds(
                in candidate, ref _candidateClusterBoundsScratch, out float boneScale, out _);
            float projectedScale = (orthographic ? projScaleY * scale : projScaleY) * boneScale;
            ReadOnlySpan<VirtualClusterNode> clusters = candidate.Mesh.Clusters;
            bool improved = false;
            for (int c = 0; c < clusters.Length; c++)
            {
                ref readonly var cluster = ref clusters[c];
                Vector3 center = deformed ? _candidateClusterBoundsScratch[c].Center : cluster.BoundsCenter;
                float radius = deformed ? _candidateClusterBoundsScratch[c].Radius : cluster.BoundsRadius;
                float distance = orthographic ? 1f :
                    MathF.Max(0.25f, Vector3.Distance(localCamera, center) - radius);
                float error = cluster.SelfError * projectedScale / distance;
                if (error > bestError)
                {
                    bestError = error;
                    bestCamera = localCamera;
                    bestProjScale = projectedScale;
                    bestOrthographic = orthographic;
                    improved = true;
                }
            }
            if (improved)
            {
                if (deformed)
                {
                    EnsureScratchLength(ref _bestClusterBoundsScratch, clusters.Length);
                    _candidateClusterBoundsScratch.AsSpan(0, clusters.Length)
                        .CopyTo(_bestClusterBoundsScratch.AsSpan(0, clusters.Length));
                    bestClusterCount = clusters.Length;
                }
                else
                {
                    bestClusterCount = 0;
                }
            }
        }
    }

    private bool TryPopulateDeformedClusterBounds(
        in VirtualGeometrySceneInstance instance,
        ref BoundingSphere[] scratch,
        out float maxBoneScale,
        out BoundingSphere deformedMeshBounds)
    {
        maxBoneScale = 1f;
        deformedMeshBounds = default;
        if (!instance.Deformation.IsValid || _deformationProvider is null ||
            !_deformationProvider.TryGetDeformation(instance.Deformation, out DeformationFrameData defData))
        {
            return false;
        }
        if (defData.CurrentBoneMatrices.IsEmpty && defData.CurrentMorphWeights.IsEmpty)
        {
            return false;
        }

        maxBoneScale = ComputeMaxBoneScale(defData.CurrentBoneMatrices);
        VirtualGeometryMesh mesh = instance.Mesh;
        int clusterCount = mesh.Clusters.Length;
        EnsureScratchLength(ref scratch, clusterCount);
        for (int c = 0; c < clusterCount; c++)
        {
            scratch[c] = mesh.ComputeDeformedClusterBounds(c, defData.CurrentBoneMatrices, defData.CurrentMorphWeights);
        }
        deformedMeshBounds = mesh.ComputeDeformedBounds(defData.CurrentBoneMatrices, defData.CurrentMorphWeights);
        return true;
    }

    private static float ComputeMaxBoneScale(ReadOnlySpan<Matrix4x4> boneMatrices)
    {
        float maxScale = 1f;
        for (int i = 0; i < boneMatrices.Length; i++)
        {
            float scale = ClusterDeformationBounds.MaximumStretch(in boneMatrices[i]);
            if (float.IsFinite(scale) && scale > maxScale)
            {
                maxScale = scale;
            }
        }
        return maxScale;
    }

    private static void EnsureScratchLength(ref BoundingSphere[] scratch, int required)
    {
        if (scratch.Length < required)
        {
            scratch = new BoundingSphere[required];
        }
    }

    private static bool IsOrthographicProjection(in Matrix4x4 projection) => MathF.Abs(projection.M44) > 0.5f;

    private static int ViewHeight(float height, uint fallback) =>
        height > 0f ? (int)MathF.Round(height) : checked((int)fallback);

    private void DrawSelectedClusters(
        RenderGraphContext ctx,
        in VirtualGeometrySceneInstance instance,
        MaterialInstance material,
        ResidentBuffers buffers,
        in FrustumPlanes frustum,
        int frameSlot,
        bool hasDeformedBounds,
        bool depthPrePass,
        bool shadowOnly = false)
    {
        uint objectIndex = _frameUploader.GetVirtualGeometryObjectIndex((int)(instance.Id & ushort.MaxValue));
        if (objectIndex == uint.MaxValue)
        {
            return;
        }

        ref readonly ObjectDataBlock stagedObject = ref _frameUploader.GetObjectData(objectIndex);
        if (stagedObject.BoneBaseIndex == uint.MaxValue)
        {
            _encoder.Bones.DropDraw();
            _renderer.DrawsDroppedLastFrame++;
            return;
        }

        ShaderFeatureFlags drawFeatures = ShaderFeatureFlags.None;
        if (stagedObject.BoneCount > 0u)
        {
            drawFeatures |= ShaderFeatureFlags.Skinned;
        }
        if (stagedObject.ActiveMorphCount > 0u)
        {
            drawFeatures |= ShaderFeatureFlags.Morph;
        }

        var library = _renderer.ShaderLibrary!;
        ShaderPassId pass = shadowOnly ? ShaderPassId.ShadowCaster
            : depthPrePass ? ShaderPassId.DepthPrePass : ShaderPassId.ForwardMain;
        byte layout = shadowOnly ? PipelineVariantCache.TargetLayoutShadowCaster
            : depthPrePass ? PipelineVariantCache.TargetLayoutDepthPrePass : PipelineVariantCache.TargetLayoutForwardMain;
        RenderStateKey state = shadowOnly || depthPrePass
            ? RenderStateKey.Create(material.RenderState.CullMode, RhiBlendMode.Opaque, RhiDepthMode.ReadWriteLessEqual)
            : material.RenderState;
        var pipelineKey = new PipelineVariantKey(
            material.Template.Shader.Id, pass, layout, state,
            material.GetPermutationKey(pass, drawFeatures));
        RhiPipelineHandle pipeline = library.Pipelines.Get(in pipelineKey);
        ctx.CommandList.SetPipeline(pipeline);

        if (!shadowOnly)
        {
            _encoder.EnsureMaterialTexturesBound(material);
        }
        else if (material.Template.Shader.HasCoverage ||
            (material.Features & ShaderFeatureFlags.AlphaTest) != 0)
        {
            _encoder.EnsureMaterialTexturesBound(material);
        }
        var drawConstants = new DrawConstantBlock
        {
            Material = material.Params,
            Draw = new DrawGpuParams
            {
                DrawFlags = material.DrawFlags,
                ObjectIndex = objectIndex,
                BoneCount = stagedObject.BoneCount,
                MorphVertexCount = (stagedObject.ActiveMorphCount > 0u || instance.Mesh.SkinInfluenceRanges.Length > 0)
                    ? buffers.MorphVertexCount
                    : 0u
            }
        };
        _encoder.WriteDrawConstants(ctx.CommandList, in drawConstants);
        if (!shadowOnly)
        {
            DrawBatchEncoder.BindMaterialTextures(ctx.CommandList, material);
        }
        else if (material.Template.Shader.HasCoverage ||
            (material.Features & ShaderFeatureFlags.AlphaTest) != 0)
        {
            DrawBatchEncoder.BindMaterialTextures(ctx.CommandList, material);
        }

        float scale = ClusterDeformationBounds.MaximumStretch(instance.WorldMatrix);
        for (int p = 0; p < instance.PagePool.PageTable.Pages.Length; p++)
        {
            var page = instance.PagePool.PageTable.Pages[p];
            int slot = instance.PagePool.Slot(page.PageId);
            if (slot < 0)
            {
                continue;
            }
            uint cursor = 0;
            uint runStart = 0;
            uint runCount = 0;
            for (uint clusterIndex = page.FirstCluster; clusterIndex < page.FirstCluster + page.ClusterCount; clusterIndex++)
            {
                ref readonly var cluster = ref instance.Mesh.Clusters[clusterIndex];
                uint count = cluster.TriangleCount * 3;
                Vector3 localCenter = hasDeformedBounds ? _drawClusterBoundsScratch[clusterIndex].Center : cluster.BoundsCenter;
                float localRadius = hasDeformedBounds ? _drawClusterBoundsScratch[clusterIndex].Radius : cluster.BoundsRadius;
                Vector3 center = Vector3.Transform(localCenter, instance.WorldMatrix);
                bool selected = instance.PagePool.IsClusterSelected(clusterIndex) &&
                    frustum.IntersectsSphere(center, localRadius * scale);
                if (selected)
                {
                    if (runCount == 0)
                    {
                        runStart = checked((uint)(slot * buffers.CornersPerPage) + cursor);
                    }
                    runCount += count;
                }
                else if (runCount != 0)
                {
                    DrawRun(ctx.CommandList, buffers, frameSlot, runStart, runCount, shadowOnly);
                    runCount = 0;
                }
                cursor += count;
            }
            if (runCount != 0)
            {
                DrawRun(ctx.CommandList, buffers, frameSlot, runStart, runCount, shadowOnly);
            }
        }
    }

    private void DrawRun(
        IRhiCommandList cmd,
        ResidentBuffers buffers,
        int frameSlot,
        uint firstIndex,
        uint indexCount,
        bool shadowOnly)
    {
        if (indexCount == 0 || !_encoder.TryConsumeDrawSlot())
        {
            return;
        }
        _encoder.BindVirtualGeometryAndDraw(
            cmd,
            buffers.VertexBuffers[frameSlot],
            buffers.IndexBuffer,
            firstIndex,
            indexCount,
            buffers.GetMorphDeltaBuffer(frameSlot),
            buffers.GetSkinInfluenceBuffer(frameSlot));
        _encoder.RecordDrawCall(isShadow: shadowOnly);
    }

    private ResidentBuffers GetBuffers(VirtualGeometryMesh mesh, VirtualGeometryPagePool pool, ulong frameIndex)
    {
        if (_residentBuffers.TryGetValue(pool, out ResidentBuffers? buffers))
        {
            if (!ReferenceEquals(buffers.Mesh, mesh))
            {
                throw new InvalidOperationException("A virtual-geometry page pool cannot be shared by different cooked meshes.");
            }
            buffers.LastUsedFrame = frameIndex;
            return buffers;
        }
        buffers = new ResidentBuffers(_device, mesh, pool);
        buffers.LastUsedFrame = frameIndex;
        _residentBuffers.Add(pool, buffers);
        return buffers;
    }

    private void ResetFrameStats(ulong frameIndex)
    {
        if (_statsFrame == frameIndex)
        {
            return;
        }
        _statsFrame = frameIndex;
        UploadedBytesLastFrame = 0;
    }

    private void CleanupUnusedPools(ReadOnlySpan<VirtualGeometrySceneInstance> instances, ulong frameIndex)
    {
        _retiredPools.Clear();
        foreach (var pair in _residentBuffers)
        {
            bool active = false;
            for (int i = 0; i < instances.Length; i++)
            {
                if (instances[i].Active && ReferenceEquals(instances[i].PagePool, pair.Key))
                {
                    active = true;
                    break;
                }
            }
            if (!active && frameIndex > pair.Value.LastUsedFrame &&
                frameIndex - pair.Value.LastUsedFrame > FrameSlots)
            {
                _retiredPools.Add(pair.Key);
            }
        }
        foreach (VirtualGeometryPagePool pool in _retiredPools)
        {
            if (_residentBuffers.Remove(pool, out ResidentBuffers? buffers))
            {
                buffers.Dispose(_device);
            }
        }
    }

    private static bool IntersectsBounds(BoundingBox bounds, in Matrix4x4 world, in FrustumPlanes frustum)
    {
        return IntersectsSphere(bounds.ToBoundingSphere(), world, frustum);
    }

    private static bool IntersectsSphere(BoundingSphere sphere, in Matrix4x4 world, in FrustumPlanes frustum)
    {
        return frustum.IntersectsSphere(Vector3.Transform(sphere.Center, world),
            sphere.Radius * ClusterDeformationBounds.MaximumStretch(world));
    }

    public void Dispose()
    {
        foreach (var buffers in _residentBuffers.Values)
        {
            buffers.Dispose(_device);
        }
        _residentBuffers.Clear();
    }

    private sealed class ResidentBuffers
    {
        private readonly uint[] _uploadedPageIds;
        private readonly AibouVertex[] _vertices;
        private readonly Vector4[] _morphScratch;
        private readonly uint[] _skinRangeScratch;
        private readonly uint[] _skinInfluenceScratch;
        private readonly RhiBufferHandle[] _vertexBuffers = new RhiBufferHandle[FrameSlots];
        private readonly RhiBufferHandle[] _morphDeltaBuffers = new RhiBufferHandle[FrameSlots];
        private readonly RhiBufferHandle[] _skinInfluenceBuffers = new RhiBufferHandle[FrameSlots];
        private readonly long _totalCorners;

        internal VirtualGeometryMesh Mesh { get; }
        internal int CornersPerPage { get; }
        internal uint MorphVertexCount => (uint)_totalCorners;
        internal RhiBufferHandle IndexBuffer { get; }
        internal RhiBufferHandle[] VertexBuffers => _vertexBuffers;
        internal ulong LastUsedFrame { get; set; }

        private readonly IRhiDevice _device;
        private readonly VirtualGeometryPagePool _pool;

        internal ResidentBuffers(IRhiDevice device, VirtualGeometryMesh mesh, VirtualGeometryPagePool pool)
        {
            Mesh = mesh;
            _device = device;
            _pool = pool;
            CornersPerPage = checked((int)(pool.PageTable.Pages.Max(page => page.IndexByteCount) / sizeof(uint)));
            _totalCorners = checked((long)CornersPerPage * pool.MaxResidentPages);
            ulong vertexBytes = checked((ulong)_totalCorners * (ulong)Unsafe.SizeOf<AibouVertex>());
            if (_totalCorners <= 0 || vertexBytes > MaxVertexBufferBytes || _totalCorners > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(pool),
                    $"Virtual mesh resident geometry buffer exceeds the {MaxVertexBufferBytes / (1024 * 1024)} MiB per-frame budget.");
            }
            _vertices = new AibouVertex[CornersPerPage];
            _morphScratch = mesh.MorphTargets.Length > 0 ? new Vector4[checked(CornersPerPage * 2)] : [];
            _skinRangeScratch = mesh.SkinInfluenceRanges.Length > 0 ? new uint[checked(CornersPerPage * 2)] : [];
            _uploadedPageIds = new uint[checked(pool.MaxResidentPages * FrameSlots)];
            Array.Fill(_uploadedPageIds, uint.MaxValue);

            ulong morphBytes = 0;
            if (mesh.MorphTargets.Length > 0)
            {
                morphBytes = checked((ulong)mesh.MorphTargets.Length * (ulong)_totalCorners * 2UL * (ulong)Unsafe.SizeOf<Vector4>());
                if (morphBytes > MaxStorageBufferBytes)
                {
                    throw new ArgumentOutOfRangeException(nameof(pool),
                        $"Virtual mesh resident morph delta buffer exceeds the {MaxStorageBufferBytes / (1024 * 1024)} MiB per-frame budget.");
                }
            }

            ulong skinBytes = 0;
            _skinInfluenceScratch = [];
            if (mesh.SkinInfluenceRanges.Length > 0 && mesh.SkinInfluences.Length > 0)
            {
                // Ranges precede the packed influences. Give each resident slot a fixed slice of both.
                int maxInfluences = 0;
                foreach (var page in pool.PageTable.Pages)
                {
                    int influences = 0;
                    for (uint c = page.FirstCluster; c < page.FirstCluster + page.ClusterCount; c++)
                    {
                        ref readonly var cluster = ref mesh.Clusters[c];
                        for (uint i = 0; i < cluster.TriangleCount * 3; i++)
                        {
                            uint vertex = mesh.Indices[cluster.IndexOffset + i];
                            influences = checked(influences + (int)mesh.SkinInfluenceRanges[vertex].Count);
                        }
                    }
                    maxInfluences = Math.Max(maxInfluences, influences);
                }
                skinBytes = checked(((ulong)_totalCorners + (ulong)maxInfluences * (ulong)pool.MaxResidentPages) * 2UL * sizeof(uint));
                if (skinBytes > MaxStorageBufferBytes)
                {
                    throw new ArgumentOutOfRangeException(nameof(pool),
                        $"Virtual mesh resident skin influence buffer exceeds the {MaxStorageBufferBytes / (1024 * 1024)} MiB per-frame budget.");
                }
                _skinInfluenceScratch = new uint[checked(maxInfluences * 2)];
            }

            try
            {
                for (int i = 0; i < FrameSlots; i++)
                {
                    _vertexBuffers[i] = device.CreateBuffer(new RhiBufferDesc(
                        vertexBytes, RhiBufferUsage.Vertex | RhiBufferUsage.CopyDst, RhiHeapType.Default,
                        StructureStrideBytes: (uint)Unsafe.SizeOf<AibouVertex>(), DebugName: $"VirtualGeometryResidentVB_{i}"));
                    if (morphBytes > 0)
                    {
                        _morphDeltaBuffers[i] = device.CreateBuffer(new RhiBufferDesc(
                            morphBytes, RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst, RhiHeapType.Default,
                            StructureStrideBytes: 16, DebugName: $"VirtualGeometryResidentMorph_{i}"));
                    }
                    if (skinBytes > 0)
                    {
                        _skinInfluenceBuffers[i] = device.CreateBuffer(new RhiBufferDesc(
                            skinBytes, RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst, RhiHeapType.Default,
                            StructureStrideBytes: sizeof(uint), DebugName: $"VirtualGeometryResidentSkin_{i}"));
                    }
                }
                IndexBuffer = device.CreateBuffer(new RhiBufferDesc(
                    checked((ulong)_totalCorners * sizeof(uint)), RhiBufferUsage.Index | RhiBufferUsage.CopyDst,
                    RhiHeapType.Default, StructureStrideBytes: sizeof(uint), DebugName: "VirtualGeometryResidentIB"));
                var indices = new uint[checked((int)_totalCorners)];
                for (uint i = 0; i < indices.Length; i++)
                {
                    indices[i] = i;
                }
                device.UploadBufferData<uint>(IndexBuffer, indices);
            }
            catch
            {
                Dispose(device);
                throw;
            }
        }

        internal RhiBufferHandle GetMorphDeltaBuffer(int frameSlot) => _morphDeltaBuffers[frameSlot];
        internal RhiBufferHandle GetSkinInfluenceBuffer(int frameSlot) => _skinInfluenceBuffers[frameSlot];

        internal int UploadResidentPages(int frameSlot)
        {
            int uploadedBytes = 0;
            bool hasMorphs = _morphDeltaBuffers[frameSlot].IsValid;
            bool hasSkinRanges = _skinInfluenceBuffers[frameSlot].IsValid;
            foreach (var page in _pool.PageTable.Pages)
            {
                int slot = _pool.Slot(page.PageId);
                if (slot < 0)
                {
                    continue;
                }
                int uploadedIndex = frameSlot * _pool.MaxResidentPages + slot;
                if (_uploadedPageIds[uploadedIndex] == page.PageId)
                {
                    continue;
                }
                int count = 0;
                int influenceStart = checked(slot * _skinInfluenceScratch.Length);
                int influenceWords = 0;
                for (uint clusterIndex = page.FirstCluster; clusterIndex < page.FirstCluster + page.ClusterCount; clusterIndex++)
                {
                    ref readonly var cluster = ref Mesh.Clusters[clusterIndex];
                    for (uint corner = 0; corner < cluster.TriangleCount * 3; corner++)
                    {
                        uint vid = Mesh.Indices[cluster.IndexOffset + corner];
                        _vertices[count] = Mesh.Vertices[vid];
                        if (hasSkinRanges)
                        {
                            AibouSkinInfluenceRange range = Mesh.SkinInfluenceRanges[vid];
                            _skinRangeScratch[count * 2] = (uint)(influenceStart + influenceWords) / 2;
                            _skinRangeScratch[count * 2 + 1] = range.Count;
                            for (uint i = 0; i < range.Count; i++)
                            {
                                ref readonly var influence = ref Mesh.SkinInfluences[range.Offset + i];
                                _skinInfluenceScratch[influenceWords++] = influence.BoneIndex;
                                _skinInfluenceScratch[influenceWords++] = BitConverter.SingleToUInt32Bits(influence.Weight);
                            }
                        }
                        count++;
                    }
                }
                _device.UploadBufferData<AibouVertex>(
                    _vertexBuffers[frameSlot], _vertices.AsSpan(0, count),
                    (ulong)slot * (ulong)CornersPerPage * (ulong)Unsafe.SizeOf<AibouVertex>());
                uploadedBytes += count * Unsafe.SizeOf<AibouVertex>();

                if (hasMorphs)
                {
                    int targetCount = Mesh.MorphTargets.Length;
                    for (int t = 0; t < targetCount; t++)
                    {
                        AibouMorphTarget target = Mesh.MorphTargets[t];
                        int morphCorner = 0;
                        for (uint clusterIndex = page.FirstCluster; clusterIndex < page.FirstCluster + page.ClusterCount; clusterIndex++)
                        {
                            ref readonly var cluster = ref Mesh.Clusters[clusterIndex];
                            for (uint corner = 0; corner < cluster.TriangleCount * 3; corner++)
                            {
                                uint vid = Mesh.Indices[cluster.IndexOffset + corner];
                                _morphScratch[morphCorner * 2] = vid < (uint)target.PositionDeltas.Length
                                    ? new Vector4(target.PositionDeltas[vid], 0f)
                                    : Vector4.Zero;
                                _morphScratch[morphCorner * 2 + 1] = vid < (uint)target.NormalDeltas.Length
                                    ? new Vector4(target.NormalDeltas[vid], 0f)
                                    : Vector4.Zero;
                                morphCorner++;
                            }
                        }
                        int morphElementCount = checked(count * 2);
                        ulong morphOffsetBytes = checked(
                            ((ulong)t * (ulong)_totalCorners + (ulong)slot * (ulong)CornersPerPage) * 2UL * (ulong)Unsafe.SizeOf<Vector4>());
                        _device.UploadBufferData<Vector4>(
                            _morphDeltaBuffers[frameSlot],
                            _morphScratch.AsSpan(0, morphElementCount),
                            morphOffsetBytes);
                        uploadedBytes += checked(morphElementCount * Unsafe.SizeOf<Vector4>());
                    }
                }

                if (hasSkinRanges)
                {
                    int skinElementCount = checked(count * 2);
                    ulong skinOffsetBytes = checked((ulong)slot * (ulong)CornersPerPage * 2UL * sizeof(uint));
                    _device.UploadBufferData<uint>(
                        _skinInfluenceBuffers[frameSlot],
                        _skinRangeScratch.AsSpan(0, skinElementCount),
                        skinOffsetBytes);
                    uploadedBytes += checked(skinElementCount * sizeof(uint));
                    if (influenceWords > 0)
                    {
                        _device.UploadBufferData<uint>(_skinInfluenceBuffers[frameSlot],
                            _skinInfluenceScratch.AsSpan(0, influenceWords),
                            checked((ulong)(_totalCorners * 2 + influenceStart) * sizeof(uint)));
                        uploadedBytes += checked(influenceWords * sizeof(uint));
                    }
                }

                _uploadedPageIds[uploadedIndex] = page.PageId;
            }
            return uploadedBytes;
        }

        internal void Dispose(IRhiDevice device)
        {
            foreach (var buffer in _vertexBuffers)
            {
                if (buffer.IsValid)
                {
                    device.DestroyBuffer(buffer);
                }
            }
            foreach (var buffer in _morphDeltaBuffers)
            {
                if (buffer.IsValid)
                {
                    device.DestroyBuffer(buffer);
                }
            }
            foreach (var buffer in _skinInfluenceBuffers)
            {
                if (buffer.IsValid)
                {
                    device.DestroyBuffer(buffer);
                }
            }
            if (IndexBuffer.IsValid)
            {
                device.DestroyBuffer(IndexBuffer);
            }
        }
    }
}
