using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Content.Assets;
using Aibou.Core.Deformation;
using Aibou.Rhi;
using Aibou.Rendering.Rays;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Caches static bottom-level acceleration structures per uploaded mesh and animated structures per instance,
/// updating a single persistent top-level acceleration structure once per frame.
/// </summary>
internal sealed class RayTracingSceneCache : IDisposable
{
    private struct CachedBlas(RhiAccelerationStructureHandle handle, uint version, uint assetGeneration, ulong lastSeenFrame)
    {
        public RhiAccelerationStructureHandle Handle = handle;
        public uint Version = version;
        public uint AssetGeneration = assetGeneration;
        public ulong LastSeenFrame = lastSeenFrame;
    }

    private sealed class AnimatedBlasEntry(
        RhiAccelerationStructureHandle handle,
        RhiBufferHandle vertexBuffer,
        uint meshVersion,
        uint assetGeneration,
        uint deformationId,
        ulong poseVersion,
        AibouVertex[] posedVertices,
        ulong lastSeenFrame)
    {
        public RhiAccelerationStructureHandle Handle = handle;
        public RhiBufferHandle VertexBuffer = vertexBuffer;
        public uint MeshVersion = meshVersion;
        public uint AssetGeneration = assetGeneration;
        public uint DeformationId = deformationId;
        public ulong PoseVersion = poseVersion;
        public AibouVertex[] PosedVertices = posedVertices;
        public ulong LastSeenFrame = lastSeenFrame;
    }

    private readonly IRhiRayTracingCapability _rt;
    private readonly IRhiRayTracingRefitCapability? _refit;
    private readonly Dictionary<uint, CachedBlas> _blasCache;
    private readonly Dictionary<(uint InstanceId, uint MeshId), AnimatedBlasEntry> _animatedBlasCache;
    private readonly uint[] _staleStaticMeshIds;
    private readonly (uint InstanceId, uint MeshId)[] _staleAnimatedKeys;
    private readonly RhiRayTracingInstance[] _instanceScratch;
    private RhiAccelerationStructureHandle _tlas;
    private IRhiDevice? _device;
    private ulong _lastUpdatedFrame = ulong.MaxValue;
    private int _lastInstanceCount;
    private bool _disposed;

    public RayTracingSceneCache(IRhiRayTracingCapability rt, int maxInstances)
    {
        _rt = rt;
        _refit = rt as IRhiRayTracingRefitCapability;
        RenderScene.ValidateCapacity(maxInstances, nameof(maxInstances));
        _blasCache = new Dictionary<uint, CachedBlas>(maxInstances);
        _animatedBlasCache = new Dictionary<(uint InstanceId, uint MeshId), AnimatedBlasEntry>(maxInstances);
        _staleStaticMeshIds = new uint[maxInstances];
        _staleAnimatedKeys = new (uint InstanceId, uint MeshId)[maxInstances];
        _instanceScratch = new RhiRayTracingInstance[maxInstances];
        _tlas = _rt.CreateTopLevelAS((uint)maxInstances);
    }

    /// <summary>Gets whether the top-level acceleration structure is valid and contains at least one instance for the current frame.</summary>
    public bool HasActiveInstances => _tlas.IsValid && _lastInstanceCount > 0;

    /// <summary>Gets the bindless SRV descriptor index of the top-level acceleration structure.</summary>
    public uint TlasSrvIndex => _tlas.IsValid ? _rt.GetAccelerationStructureSrvIndex(_tlas) : 0u;

    /// <summary>
    /// Ensures bottom-level acceleration structures exist for all active scene meshes and updates the
    /// top-level acceleration structure once per frame.
    /// </summary>
    public bool EnsureUpdated(RenderGraph.RenderGraphContext ctx)
    {
        if (_disposed || !_tlas.IsValid)
        {
            return false;
        }

        _device = ctx.Device;
        ulong frameIndex = ctx.FrameIndex;
        if (_lastUpdatedFrame == frameIndex)
        {
            return _lastInstanceCount > 0;
        }

        if (ctx.Scene.ActiveInstanceCount > _instanceScratch.Length)
        {
            throw new InvalidOperationException($"Scene has {ctx.Scene.ActiveInstanceCount} active instances, exceeding TLAS capacity {_instanceScratch.Length}.");
        }

        var meshCache = ctx.Renderer.Uploader.MeshCache;
        Span<RenderInstance> sceneInstances = ctx.Scene.GetInstancesSpan();
        uint vertexStride = (uint)Unsafe.SizeOf<AibouVertex>();

        int count = 0;
        for (int i = 0; i < sceneInstances.Length; i++)
        {
            ref readonly RenderInstance inst = ref sceneInstances[i];
            if (!inst.Active || !inst.Mesh.IsValid)
            {
                continue;
            }

            uint meshId = inst.Mesh.Id;
            if (!meshCache.TryGetValue(meshId, out GpuMeshRecord mesh) || !mesh.Uploaded || mesh.VertexCount == 0u || mesh.IndexCount == 0u)
            {
                continue;
            }

            uint rayInstanceId = GetRayTracingInstanceId(inst.Id);
            RhiAccelerationStructureHandle blas;
            if (inst.Deformation.IsValid)
            {
                if (_refit is null ||
                    ctx.Renderer.DeformationProvider is not IDeformationProvider deformationProvider ||
                    !deformationProvider.TryGetDeformation(inst.Deformation, out DeformationFrameData deformation) ||
                    !ctx.Renderer.Uploader.TryGetMeshAsset(inst.Mesh, out AibouMesh? meshAsset) ||
                    meshAsset is null ||
                    RequiresBoneMatrices(meshAsset) && deformation.CurrentBoneMatrices.IsEmpty)
                {
                    continue;
                }

                blas = GetOrUpdateAnimatedBlas(
                    ctx,
                    (inst.Id, meshId),
                    inst.Mesh.Generation,
                    inst.Deformation.Value,
                    in deformation,
                    meshAsset,
                    in mesh,
                    vertexStride,
                    frameIndex);
            }
            else
            {
                blas = GetOrBuildStaticBlas(meshId, inst.Mesh.Generation, in mesh, vertexStride, frameIndex);
            }

            if (!blas.IsValid)
            {
                continue;
            }

            _instanceScratch[count++] = new RhiRayTracingInstance
            {
                Transform = inst.WorldMatrix,
                InstanceId = rayInstanceId,
                InstanceMask = 0xFF,
                BlasHandle = blas
            };
        }

        EvictStaleEntries(frameIndex);
        if (count > 0)
        {
            _rt.UpdateTopLevelAS(ctx.CommandList, _tlas, _instanceScratch.AsSpan(0, count));
        }

        _lastInstanceCount = count;
        _lastUpdatedFrame = frameIndex;
        return count > 0;
    }

    private static bool RequiresBoneMatrices(AibouMesh mesh)
    {
        if (mesh.SkinInfluences.Length > 0)
        {
            return true;
        }

        foreach (AibouVertex vertex in mesh.Vertices)
        {
            Vector4 weights = vertex.BoneWeights;
            if (weights.X != 0f || weights.Y != 0f || weights.Z != 0f || weights.W != 0f)
            {
                return true;
            }
        }

        return false;
    }

    private RhiAccelerationStructureHandle GetOrBuildStaticBlas(
        uint meshId,
        uint assetGeneration,
        in GpuMeshRecord mesh,
        uint vertexStride,
        ulong frameIndex)
    {
        if (_blasCache.TryGetValue(meshId, out CachedBlas cached))
        {
            if (cached.Version == mesh.Version && cached.AssetGeneration == assetGeneration && cached.Handle.IsValid)
            {
                cached.LastSeenFrame = frameIndex;
                _blasCache[meshId] = cached;
                return cached.Handle;
            }

            if (cached.Handle.IsValid)
            {
                _rt.DestroyAccelerationStructure(cached.Handle);
            }
        }

        RhiAccelerationStructureHandle handle = _rt.CreateBottomLevelAS(
            mesh.VertexBuffer,
            mesh.VertexCount,
            vertexStride,
            mesh.IndexBuffer,
            mesh.IndexCount);
        _blasCache[meshId] = new CachedBlas(handle, mesh.Version, assetGeneration, frameIndex);
        return handle;
    }

    private RhiAccelerationStructureHandle GetOrUpdateAnimatedBlas(
        RenderGraph.RenderGraphContext ctx,
        (uint InstanceId, uint MeshId) key,
        uint assetGeneration,
        uint deformationId,
        in DeformationFrameData deformation,
        AibouMesh meshAsset,
        in GpuMeshRecord mesh,
        uint vertexStride,
        ulong frameIndex)
    {
        if (_device is null || _refit is null)
        {
            return RhiAccelerationStructureHandle.Invalid;
        }

        if (_animatedBlasCache.TryGetValue(key, out AnimatedBlasEntry? cached) &&
            (cached.MeshVersion != mesh.Version || cached.AssetGeneration != assetGeneration ||
                cached.DeformationId != deformationId || !cached.Handle.IsValid || !cached.VertexBuffer.IsValid))
        {
            DestroyAnimatedBlas(cached);
            _animatedBlasCache.Remove(key);
            cached = null;
        }

        if (cached is null)
        {
            var posedVertices = new AibouVertex[checked((int)mesh.VertexCount)];
            RayGeometryPose.WritePosedVertices(meshAsset, in deformation, posedVertices);
            RhiBufferHandle vertexBuffer = _device.CreateBuffer(new RhiBufferDesc(
                (ulong)mesh.VertexCount * vertexStride,
                RhiBufferUsage.Vertex | RhiBufferUsage.CopyDst,
                RhiHeapType.Default,
                StructureStrideBytes: vertexStride,
                DebugName: $"RayTracingPose_{key.MeshId}_{key.InstanceId}"));
            if (!vertexBuffer.IsValid)
            {
                return RhiAccelerationStructureHandle.Invalid;
            }
            try
            {
                _device.UploadBufferData(vertexBuffer, posedVertices);
                RhiAccelerationStructureHandle handle = _rt.CreateBottomLevelAS(
                    vertexBuffer,
                    mesh.VertexCount,
                    vertexStride,
                    mesh.IndexBuffer,
                    mesh.IndexCount);
                if (!handle.IsValid)
                {
                    _device.DestroyBuffer(vertexBuffer);
                    return RhiAccelerationStructureHandle.Invalid;
                }
                cached = new AnimatedBlasEntry(
                    handle,
                    vertexBuffer,
                    mesh.Version,
                    assetGeneration,
                    deformationId,
                    deformation.PoseVersion,
                    posedVertices,
                    frameIndex);
                _animatedBlasCache.Add(key, cached);
                return handle;
            }
            catch
            {
                _device.DestroyBuffer(vertexBuffer);
                throw;
            }
        }

        cached.LastSeenFrame = frameIndex;
        if (cached.PoseVersion != deformation.PoseVersion)
        {
            RayGeometryPose.WritePosedVertices(meshAsset, in deformation, cached.PosedVertices);
            _device.UploadBufferData(cached.VertexBuffer, cached.PosedVertices);
            _refit.RefitBottomLevelAS(
                ctx.CommandList,
                cached.Handle,
                cached.VertexBuffer,
                mesh.VertexCount,
                vertexStride);
            cached.PoseVersion = deformation.PoseVersion;
        }

        return cached.Handle;
    }

    private void EvictStaleEntries(ulong frameIndex)
    {
        int staleCount = 0;
        foreach (KeyValuePair<uint, CachedBlas> pair in _blasCache)
        {
            if (pair.Value.LastSeenFrame != frameIndex)
            {
                _staleStaticMeshIds[staleCount++] = pair.Key;
            }
        }
        for (int i = 0; i < staleCount; i++)
        {
            uint meshId = _staleStaticMeshIds[i];
            CachedBlas entry = _blasCache[meshId];
            if (entry.Handle.IsValid)
            {
                _rt.DestroyAccelerationStructure(entry.Handle);
            }
            _blasCache.Remove(meshId);
        }

        staleCount = 0;
        foreach (KeyValuePair<(uint InstanceId, uint MeshId), AnimatedBlasEntry> pair in _animatedBlasCache)
        {
            if (pair.Value.LastSeenFrame != frameIndex)
            {
                _staleAnimatedKeys[staleCount++] = pair.Key;
            }
        }
        for (int i = 0; i < staleCount; i++)
        {
            var key = _staleAnimatedKeys[i];
            AnimatedBlasEntry entry = _animatedBlasCache[key];
            DestroyAnimatedBlas(entry);
            _animatedBlasCache.Remove(key);
        }
    }

    private void DestroyAnimatedBlas(AnimatedBlasEntry entry)
    {
        if (entry.Handle.IsValid)
        {
            _rt.DestroyAccelerationStructure(entry.Handle);
        }
        if (entry.VertexBuffer.IsValid)
        {
            _device?.DestroyBuffer(entry.VertexBuffer);
            entry.VertexBuffer = RhiBufferHandle.Invalid;
        }
    }

    internal static uint GetRayTracingInstanceId(uint instanceId)
    {
        if ((instanceId & 0xFF000000u) != 0)
        {
            throw new InvalidOperationException(
                $"Render instance ID {instanceId} exceeds the 24-bit ray-tracing instance ID range and would alias another instance.");
        }

        return instanceId;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (CachedBlas entry in _blasCache.Values)
        {
            if (entry.Handle.IsValid)
            {
                _rt.DestroyAccelerationStructure(entry.Handle);
            }
        }

        _blasCache.Clear();
        foreach (AnimatedBlasEntry entry in _animatedBlasCache.Values)
        {
            DestroyAnimatedBlas(entry);
        }
        _animatedBlasCache.Clear();
        if (_tlas.IsValid)
        {
            _rt.DestroyAccelerationStructure(_tlas);
            _tlas = RhiAccelerationStructureHandle.Invalid;
        }
    }
}
