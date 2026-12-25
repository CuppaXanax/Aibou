using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.VirtualGeometry;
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
    private readonly RendererSubsystem _renderer;
    private readonly IRhiDevice _device;
    private readonly IContentManager? _content;
    private readonly FrameObjectUploader _frameUploader;
    private readonly DrawBatchEncoder _encoder;
    private readonly Dictionary<VirtualGeometryPagePool, ResidentBuffers> _residentBuffers = new();
    private readonly List<VirtualGeometryPagePool> _retiredPools = [];
    private readonly List<VirtualGeometryPagePool> _framePools = [];
    private ulong _statsFrame = ulong.MaxValue;
    private ulong _streamingFrame = ulong.MaxValue;

    internal int UploadedBytesLastFrame { get; private set; }

    internal VirtualGeometrySceneDraw(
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
                material is null || material.RenderState.BlendMode != RhiBlendMode.Opaque ||
                !IntersectsBounds(instance.Mesh.Bounds, instance.WorldMatrix, in frustum))
            {
                continue;
            }

            int frameSlot = (int)(ctx.FrameIndex % FrameSlots);
            UploadedBytesLastFrame += buffers.UploadResidentPages(frameSlot);
            DrawSelectedClusters(ctx, instance, material, buffers, in frustum, frameSlot, depthPrePass, shadowOnly);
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
                material is null || material.RenderState.BlendMode != RhiBlendMode.Opaque ||
                !IntersectsBounds(instance.Mesh.Bounds, instance.WorldMatrix, in frustum))
            {
                continue;
            }

            ResidentBuffers buffers = GetBuffers(instance.Mesh, instance.PagePool, ctx.FrameIndex);
            int frameSlot = (int)(ctx.FrameIndex % FrameSlots);
            UploadedBytesLastFrame += buffers.UploadResidentPages(frameSlot);
            DrawSelectedClusters(ctx, instance, material, buffers, in frustum, frameSlot, depthPrePass: false, shadowOnly: true);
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

        ConsiderStreamingView(instances, pagePool, scene.Camera.Position,
            scene.Camera.ProjectionMatrix.M22, checked((int)scene.Camera.ViewportHeight),
            bestOrthographic, ref errorThreshold, ref bestError, ref bestCamera,
            ref bestProjScale, ref bestOrthographic);

        for (int viewIndex = 0; viewIndex < scene.ViewCount; viewIndex++)
        {
            ref readonly RenderView view = ref scene.Views[viewIndex];
            bool orthographic = IsOrthographicProjection(view.Proj);
            int height = ViewHeight(view.Viewport.Height, scene.Camera.ViewportHeight);
            ConsiderStreamingView(instances, pagePool, view.Position, view.Proj.M22, height,
                orthographic, ref errorThreshold, ref bestError, ref bestCamera,
                ref bestProjScale, ref bestOrthographic);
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
                ref bestProjScale, ref bestOrthographic);
        }

        pagePool.UpdateStreaming(bestCamera,
            float.IsFinite(errorThreshold) ? errorThreshold : 1.5f,
            bestProjScale, bestOrthographic);
    }

    private static void UpdateViewCutsForPools(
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
                float scale = MaxAxisScale(candidate.WorldMatrix);
                foreach (ref readonly var cluster in candidate.Mesh.Clusters.AsSpan())
                {
                    float projectedScale = orthographic ? projScaleY * scale : projScaleY;
                    float distance = orthographic ? 1f : MathF.Max(
                        0.25f, Vector3.Distance(localCamera, cluster.BoundsCenter) - cluster.BoundsRadius);
                    float error = cluster.SelfError * projectedScale / distance;
                    if (error > bestError)
                    {
                        bestError = error;
                        bestCamera = localCamera;
                        bestProjScale = projectedScale;
                    }
                }
            }
            instance.PagePool.SelectView(bestCamera,
                float.IsFinite(errorThreshold) ? errorThreshold : 1.5f,
                bestProjScale, orthographic);
        }
    }

    private static void ConsiderStreamingView(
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
        ref bool bestOrthographic)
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
            float scale = MaxAxisScale(candidate.WorldMatrix);
            float projectedScale = orthographic ? projScaleY * scale : projScaleY;
            foreach (ref readonly var cluster in candidate.Mesh.Clusters.AsSpan())
            {
                float distance = orthographic ? 1f :
                    MathF.Max(0.25f, Vector3.Distance(localCamera, cluster.BoundsCenter) - cluster.BoundsRadius);
                float error = cluster.SelfError * projectedScale / distance;
                if (error > bestError)
                {
                    bestError = error;
                    bestCamera = localCamera;
                    bestProjScale = projectedScale;
                    bestOrthographic = orthographic;
                }
            }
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
        bool depthPrePass,
        bool shadowOnly = false)
    {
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
            material.GetPermutationKey(pass, ShaderFeatureFlags.None));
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
                ObjectIndex = _frameUploader.GetVirtualGeometryObjectIndex(
                    (int)(instance.Id & ushort.MaxValue))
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

        float scale = MaxAxisScale(instance.WorldMatrix);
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
                Vector3 center = Vector3.Transform(cluster.BoundsCenter, instance.WorldMatrix);
                bool selected = instance.PagePool.IsClusterSelected(clusterIndex) &&
                    frustum.IntersectsSphere(center, cluster.BoundsRadius * scale);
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
            cmd, buffers.VertexBuffers[frameSlot], buffers.IndexBuffer, firstIndex, indexCount);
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
        var sphere = bounds.ToBoundingSphere().Transform(world);
        return frustum.IntersectsSphere(sphere.Center, sphere.Radius);
    }

    private static float MaxAxisScale(in Matrix4x4 world) => MathF.Max(
        Vector3.TransformNormal(Vector3.UnitX, world).Length(),
        MathF.Max(
            Vector3.TransformNormal(Vector3.UnitY, world).Length(),
            Vector3.TransformNormal(Vector3.UnitZ, world).Length()));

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
        private readonly RhiBufferHandle[] _vertexBuffers = new RhiBufferHandle[FrameSlots];

        internal VirtualGeometryMesh Mesh { get; }
        internal int CornersPerPage { get; }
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
            long totalCorners = checked((long)CornersPerPage * pool.MaxResidentPages);
            ulong vertexBytes = checked((ulong)totalCorners * (ulong)Unsafe.SizeOf<AibouVertex>());
            if (totalCorners <= 0 || vertexBytes > MaxVertexBufferBytes || totalCorners > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(pool),
                    $"Virtual mesh resident geometry buffer exceeds the {MaxVertexBufferBytes / (1024 * 1024)} MiB per-frame budget.");
            }
            _vertices = new AibouVertex[CornersPerPage];
            _uploadedPageIds = new uint[checked(pool.MaxResidentPages * FrameSlots)];
            Array.Fill(_uploadedPageIds, uint.MaxValue);
            for (int i = 0; i < FrameSlots; i++)
            {
                _vertexBuffers[i] = device.CreateBuffer(new RhiBufferDesc(
                    vertexBytes, RhiBufferUsage.Vertex | RhiBufferUsage.CopyDst, RhiHeapType.Default,
                    StructureStrideBytes: (uint)Unsafe.SizeOf<AibouVertex>(), DebugName: $"VirtualGeometryResidentVB_{i}"));
            }
            IndexBuffer = device.CreateBuffer(new RhiBufferDesc(
                checked((ulong)totalCorners * sizeof(uint)), RhiBufferUsage.Index | RhiBufferUsage.CopyDst,
                RhiHeapType.Default, StructureStrideBytes: sizeof(uint), DebugName: "VirtualGeometryResidentIB"));
            var indices = new uint[checked((int)totalCorners)];
            for (uint i = 0; i < indices.Length; i++)
            {
                indices[i] = i;
            }
            device.UploadBufferData<uint>(IndexBuffer, indices);
        }

        internal int UploadResidentPages(int frameSlot)
        {
            int uploadedBytes = 0;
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
                for (uint clusterIndex = page.FirstCluster; clusterIndex < page.FirstCluster + page.ClusterCount; clusterIndex++)
                {
                    ref readonly var cluster = ref Mesh.Clusters[clusterIndex];
                    for (uint corner = 0; corner < cluster.TriangleCount * 3; corner++)
                    {
                        _vertices[count++] = Mesh.Vertices[Mesh.Indices[cluster.IndexOffset + corner]];
                    }
                }
                _device.UploadBufferData<AibouVertex>(
                    _vertexBuffers[frameSlot], _vertices.AsSpan(0, count),
                    (ulong)slot * (ulong)CornersPerPage * (ulong)Unsafe.SizeOf<AibouVertex>());
                _uploadedPageIds[uploadedIndex] = page.PageId;
                uploadedBytes += count * Unsafe.SizeOf<AibouVertex>();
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
            if (IndexBuffer.IsValid)
            {
                device.DestroyBuffer(IndexBuffer);
            }
        }
    }
}
