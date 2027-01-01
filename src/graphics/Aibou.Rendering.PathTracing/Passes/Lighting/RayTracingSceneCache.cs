using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Deformation;
using Aibou.Content.VirtualGeometry;
using Aibou.Rendering.Dispatch;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.PathTracing.Shaders.Modules;
using Aibou.Rendering.VirtualGeometry;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Caches static bottom-level acceleration structures per uploaded mesh and animated structures per instance,
/// updating a single persistent top-level acceleration structure once per frame, together with the per-instance
/// geometry and material records that let ray hits evaluate the same surfaces as raster draws.
/// </summary>
internal sealed class RayTracingSceneCache : IDisposable
{
    private struct CachedBlas(RHIAccelerationStructureHandle handle, uint version, uint assetGeneration, ulong lastSeenFrame)
    {
        public RHIAccelerationStructureHandle Handle = handle;
        public uint Version = version;
        public uint AssetGeneration = assetGeneration;
        public ulong LastSeenFrame = lastSeenFrame;
    }

    private sealed class AnimatedBlasEntry(
        RHIAccelerationStructureHandle handle,
        RHIBufferHandle vertexBuffer,
        uint meshVersion,
        uint assetGeneration,
        uint deformationId,
        ulong poseVersion,
        AibouVertex[] posedVertices,
        ulong lastSeenFrame)
    {
        public RHIAccelerationStructureHandle Handle = handle;
        public RHIBufferHandle VertexBuffer = vertexBuffer;
        public uint MeshVersion = meshVersion;
        public uint AssetGeneration = assetGeneration;
        public uint DeformationId = deformationId;
        public ulong PoseVersion = poseVersion;
        public AibouVertex[] PosedVertices = posedVertices;
        public ulong LastSeenFrame = lastSeenFrame;
    }

    private sealed class VirtualGeometryEntry(ulong id, VirtualGeometryRayProxy proxy, in GpuMeshRecord mesh)
    {
        public readonly ulong Id = id;
        public readonly VirtualGeometryRayProxy Proxy = proxy;
        public readonly GpuMeshRecord Mesh = mesh;
        public ulong LastSeenFrame;
    }

    private const int RecordWords = (int)RaySurfaceModule.RecordStride;
    private const int MaterialWordOffset = 8;
    private const ulong VirtualIdBit = 1UL << 32;

    private readonly IRHIRayTracingCapability _rt;
    private readonly IRHIRayTracingRefitCapability? _refit;
    private readonly Dictionary<ulong, CachedBlas> _blasCache = [];
    private readonly Dictionary<(ulong InstanceId, ulong MeshId), AnimatedBlasEntry> _animatedBlasCache = [];
    private readonly Dictionary<VirtualGeometryMesh, VirtualGeometryEntry> _virtualGeometry = [];
    private readonly List<ulong> _staleStaticMeshIds = [];
    private const int InitialRecordCapacity = 256;
    private readonly List<(ulong InstanceId, ulong MeshId)> _staleAnimatedKeys = [];
    private readonly List<VirtualGeometryMesh> _staleVirtualGeometry = [];
    private readonly RHIBufferHandle[] _recordBuffers = new RHIBufferHandle[RendererResourceSet.FrameSlotCount];
    private readonly int[] _recordCapacities = new int[RendererResourceSet.FrameSlotCount];
    private RHIRayTracingInstance[] _instanceScratch;
    private uint[] _records;
    private int _tlasCapacity;
    private RHIAccelerationStructureHandle _tlas;
    private IRHIDevice? _device;
    private ulong _lastUpdatedFrame = ulong.MaxValue;
    private ulong _nextVirtualId;
    private int _lastInstanceCount;
    private int _refitCount;
    private int _buildCount;
    private bool _warned;
    private bool _disposed;

    public RayTracingSceneCache(IRHIRayTracingCapability rt, int maxInstances)
    {
        _rt = rt;
        _refit = rt as IRHIRayTracingRefitCapability;
        RenderScene.ValidateCapacity(maxInstances, nameof(maxInstances));
        _instanceScratch = new RHIRayTracingInstance[maxInstances];
        _records = new uint[System.Math.Min(maxInstances, InitialRecordCapacity) * RecordWords];
        _tlasCapacity = maxInstances;
        _tlas = _rt.CreateTopLevelAS((uint)maxInstances);
    }

    /// <summary>Gets whether the top-level acceleration structure is valid and contains at least one instance for the current frame.</summary>
    public bool HasActiveInstances => _tlas.IsValid && _lastInstanceCount > 0;

    /// <summary>Gets the bindless SRV descriptor index of the top-level acceleration structure.</summary>
    public uint TlasSrvIndex => _tlas.IsValid ? _rt.GetAccelerationStructureSrvIndex(_tlas) : 0u;

    /// <summary>Gets the bindless SRV descriptor index of the instance records for the latest updated frame.</summary>
    public uint RecordSrvIndex { get; private set; }
    internal bool OpaqueShadowCastersOnly { get; private set; }

    /// <summary>Gets how the latest updated frame represented the scene.</summary>
    public RaySceneDiagnostics Diagnostics { get; private set; }

    /// <summary>Gets the instance records of the latest updated frame.</summary>
    internal ReadOnlySpan<uint> Records => _records.AsSpan(0, _lastInstanceCount * RecordWords);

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

        var meshCache = ctx.Renderer.Uploader.MeshCache;
        FrameObjectUploader? objects = ctx.Renderer.FrameObjects;
        uint vertexStride = (uint)Unsafe.SizeOf<AibouVertex>();
        _refitCount = 0;
        OpaqueShadowCastersOnly = true;
        _buildCount = 0;
        int count = 0;
        long triangles = 0;
        int meshUnavailable = 0, structureUnavailable = 0, restPose = 0, approximated = 0, displaced = 0, coarse = 0;

        Span<RenderInstance> sceneInstances = ctx.Scene.GetInstancesSpan();
        for (int i = 0; i < sceneInstances.Length; i++)
        {
            ref readonly RenderInstance inst = ref sceneInstances[i];
            if (!inst.Active || inst.DrawDomain != default)
            {
                continue;
            }

            uint meshId = inst.Mesh.Id;
            if (!inst.Mesh.IsValid || !meshCache.TryGetValue(meshId, out GpuMeshRecord mesh) || !mesh.Uploaded ||
                mesh.VertexCount == 0u || mesh.IndexCount == 0u)
            {
                meshUnavailable++;
                continue;
            }

            ctx.Renderer.Uploader.TryGetMeshAsset(inst.Mesh, out AibouMesh? asset);
            // The index buffer concatenates every LOD; rays always trace the full-detail one, which comes first.
            uint indexCount = asset is { Lods.Length: > 0 } ? asset.Lods[0].IndexCount : mesh.IndexCount;
            RHIAccelerationStructureHandle blas = GetBlas(
                ctx, inst.Id, meshId, inst.Mesh.Generation, inst.Deformation, asset, in mesh, indexCount, vertexStride,
                frameIndex, ref restPose, out RHIBufferHandle vertexBuffer);
            if (!blas.IsValid)
            {
                structureUnavailable++;
                continue;
            }

            AddInstance(ctx, count++, inst.Material, inst.WorldMatrix, blas, vertexBuffer, mesh.IndexBuffer,
                objects?.GetObjectIndex(i) ?? 0u, ref approximated, ref displaced);
            triangles += indexCount / 3u;
        }

        ReadOnlySpan<VirtualGeometrySceneInstance> virtualInstances = ctx.Scene.GetVirtualGeometryInstancesSpan();
        for (int i = 0; i < virtualInstances.Length; i++)
        {
            ref readonly VirtualGeometrySceneInstance inst = ref virtualInstances[i];
            if (!inst.Active)
            {
                continue;
            }

            uint objectIndex = objects?.GetVirtualGeometryObjectIndex(i) ?? 0u;
            VirtualGeometryEntry entry = GetVirtualGeometry(inst.Mesh, vertexStride);
            entry.LastSeenFrame = frameIndex;
            if (entry.Mesh.IndexCount == 0u || objectIndex == uint.MaxValue)
            {
                meshUnavailable++;
                continue;
            }

            RHIAccelerationStructureHandle blas = GetBlas(
                ctx, inst.Id | VirtualIdBit, entry.Id, 0u, inst.Deformation, entry.Proxy.Mesh, in entry.Mesh,
                entry.Mesh.IndexCount, vertexStride, frameIndex, ref restPose, out RHIBufferHandle vertexBuffer);
            if (!blas.IsValid)
            {
                structureUnavailable++;
                continue;
            }

            AddInstance(ctx, count++, inst.Material, inst.WorldMatrix, blas, vertexBuffer, entry.Mesh.IndexBuffer,
                objectIndex, ref approximated, ref displaced);
            triangles += entry.Mesh.IndexCount / 3u;
            coarse += entry.Proxy.IsLeafCut ? 0 : 1;
        }

        EvictStaleEntries(frameIndex);
        if (count > 0)
        {
            if (count > _tlasCapacity)
            {
                _rt.DestroyAccelerationStructure(_tlas);
                _tlasCapacity = _instanceScratch.Length;
                _tlas = _rt.CreateTopLevelAS((uint)_tlasCapacity);
            }
            UploadRecords(ctx.Device, (int)(frameIndex % (ulong)_recordBuffers.Length), count);
            _rt.UpdateTopLevelAS(ctx.CommandList, _tlas, _instanceScratch.AsSpan(0, count));
        }

        _lastInstanceCount = count;
        _lastUpdatedFrame = frameIndex;
        Diagnostics = new RaySceneDiagnostics
        {
            Instances = count,
            Triangles = triangles,
            OmittedMeshUnavailable = meshUnavailable,
            OmittedAccelerationStructureUnavailable = structureUnavailable,
            RestPoseInstances = restPose,
            ApproximatedSurfaces = approximated,
            IgnoredVertexModifiers = displaced,
            CoarseVirtualGeometry = coarse,
            RefitCount = _refitCount,
            BuildCount = _buildCount
        };
        if (!_warned && restPose + structureUnavailable + approximated + displaced + coarse > 0)
        {
            _warned = true;
            System.Diagnostics.Trace.TraceWarning(
                $"Ray effects approximate this scene: {Diagnostics}. See RendererSubsystem.RayScene for per-frame counts.");
        }
        return count > 0;
    }

    private RHIAccelerationStructureHandle GetBlas(
        RenderGraph.RenderGraphContext ctx, ulong instanceId, ulong meshId, uint assetGeneration,
        DeformationHandle deformationHandle, AibouMesh? asset, in GpuMeshRecord mesh, uint indexCount,
        uint vertexStride, ulong frameIndex, ref int restPose, out RHIBufferHandle vertexBuffer)
    {
        if (deformationHandle.IsValid)
        {
            if (asset is not null &&
                ctx.Renderer.DeformationProvider is IDeformationProvider provider &&
                provider.TryGetDeformation(deformationHandle, out DeformationFrameData deformation) &&
                !(deformation.CurrentBoneMatrices.IsEmpty && RequiresBoneMatrices(asset)))
            {
                return GetOrUpdateAnimatedBlas(
                    ctx, (instanceId, meshId), assetGeneration, deformationHandle.Value, in deformation, asset, in mesh,
                    indexCount, vertexStride, frameIndex, out vertexBuffer);
            }
            restPose++;
        }

        vertexBuffer = mesh.VertexBuffer;
        return GetOrBuildStaticBlas(meshId, assetGeneration, in mesh, indexCount, vertexStride, frameIndex);
    }

    private void AddInstance(
        RenderGraph.RenderGraphContext ctx, int index, AssetHandle<AibouMaterial> materialHandle, in Matrix4x4 world,
        RHIAccelerationStructureHandle blas, RHIBufferHandle vertexBuffer, RHIBufferHandle indexBuffer, uint objectIndex,
        ref int approximated, ref int displaced)
    {
        if (index >= 1 << 24)
        {
            throw new InvalidOperationException("The ray-tracing scene exceeds the 24-bit instance index range.");
        }
        if (index == _instanceScratch.Length)
        {
            Array.Resize(ref _instanceScratch, index * 2);
        }
        if ((index + 1) * RecordWords > _records.Length)
        {
            Array.Resize(ref _records, _records.Length * 2);
        }

        _instanceScratch[index] = new RHIRayTracingInstance
        {
            Transform = world,
            InstanceId = (uint)index,
            InstanceMask = 0xFF,
            BlasHandle = blas
        };

        MaterialInstance? material = null;
        ctx.Renderer.Materials?.TryGetInstance(materialHandle, out material);
        Span<uint> record = _records.AsSpan(index * RecordWords, RecordWords);
        record[0] = ctx.Device.GetBindlessIndex(vertexBuffer).Index;
        record[1] = ctx.Device.GetBindlessIndex(indexBuffer).Index;
        record[2] = objectIndex;
        record[3] = GetFlags(material);
        OpaqueShadowCastersOnly &= (record[3] & (RaySurfaceModule.AlphaTestFlag | RaySurfaceModule.BlendFlag)) == 0;
        record[4] = material?.DrawFlags ?? 0u;
        record[5..MaterialWordOffset].Clear();
        MaterialGpuParams parameters = material?.Params ?? MaterialGpuParams.CreateDefault();
        MemoryMarshal.Cast<MaterialGpuParams, uint>(MemoryMarshal.CreateReadOnlySpan(ref parameters, 1))
            .CopyTo(record[MaterialWordOffset..]);

        if (material is not null)
        {
            var shader = material.Template.Shader;
            if (DrawBatchEncoder.RequiresVertexModifier(material))
            {
                displaced++;
            }
            if (!RaySceneSnapshot.IsStockShader(shader) || shader.HasEvaluator || shader.HasCoverage || shader.HasLightEvaluator || shader.HasSurfaceLighting)
            {
                approximated++;
            }
        }
    }

    internal static uint GetFlags(MaterialInstance? material)
    {
        if (material is null)
        {
            return 0u;
        }

        RenderStateKey state = material.RenderState;
        uint flags = (uint)material.Template.ShadingModel << RaySurfaceModule.ShadingModelShift |
            (uint)state.BlendMode << RaySurfaceModule.BlendModeShift;
        if (material.Params.EmissiveCutoff.W > 0.001f)
        {
            flags |= RaySurfaceModule.AlphaTestFlag;
        }
        if (state.BlendMode != RHIBlendMode.Opaque)
        {
            flags |= RaySurfaceModule.BlendFlag;
        }
        if ((material.Features & ShaderFeatureFlags.NormalMap) != 0)
        {
            flags |= RaySurfaceModule.NormalMapFlag;
        }
        if ((material.Features & ShaderFeatureFlags.DoubleSided) != 0)
        {
            flags |= RaySurfaceModule.FlipBackNormalFlag;
        }
        return state.CullMode switch
        {
            RHICullMode.None => flags | RaySurfaceModule.CullNoneFlag,
            RHICullMode.Front => flags | RaySurfaceModule.CullFrontFlag,
            _ => flags
        };
    }

    private void UploadRecords(IRHIDevice device, int slot, int count)
    {
        if (_recordCapacities[slot] < count)
        {
            if (_recordBuffers[slot].IsValid)
            {
                device.DestroyBuffer(_recordBuffers[slot]);
            }
            _recordCapacities[slot] = _records.Length / RecordWords;
            _recordBuffers[slot] = device.CreateBuffer(new RHIBufferDesc(
                (ulong)MemoryMarshal.AsBytes<uint>(_records).Length, RHIBufferUsage.ShaderResource, RHIHeapType.Upload,
                StructureStrideBytes: sizeof(uint), DebugName: $"RaySceneRecords_{slot}"));
        }
        device.UploadBufferData<uint>(_recordBuffers[slot], _records.AsSpan(0, checked(count * RecordWords)));
        RecordSrvIndex = device.GetBindlessIndex(_recordBuffers[slot]).Index;
    }

    private VirtualGeometryEntry GetVirtualGeometry(VirtualGeometryMesh source, uint vertexStride)
    {
        if (_virtualGeometry.TryGetValue(source, out VirtualGeometryEntry? entry))
        {
            return entry;
        }

        VirtualGeometryRayProxy proxy = VirtualGeometryRayProxy.For(source);
        GpuMeshRecord mesh = default;
        if (proxy.Mesh.Indices.Length > 0)
        {
            mesh.VertexBuffer = _device!.CreateBuffer(new RHIBufferDesc(
                (ulong)proxy.Mesh.Vertices.Length * vertexStride,
                RHIBufferUsage.Vertex | RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst,
                RHIHeapType.Default, StructureStrideBytes: vertexStride, DebugName: $"RayVirtualVB_{source.Name}"));
            _device.UploadBufferData<AibouVertex>(mesh.VertexBuffer, proxy.Mesh.Vertices);
            mesh.IndexBuffer = _device.CreateBuffer(new RHIBufferDesc(
                (ulong)proxy.Mesh.Indices.Length * sizeof(uint),
                RHIBufferUsage.Index | RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst,
                RHIHeapType.Default, StructureStrideBytes: sizeof(uint), DebugName: $"RayVirtualIB_{source.Name}"));
            _device.UploadBufferData<uint>(mesh.IndexBuffer, proxy.Mesh.Indices);
            mesh.VertexCount = (uint)proxy.Mesh.Vertices.Length;
            mesh.IndexCount = (uint)proxy.Mesh.Indices.Length;
            mesh.Uploaded = true;
        }
        entry = new VirtualGeometryEntry(VirtualIdBit | _nextVirtualId++, proxy, in mesh);
        _virtualGeometry.Add(source, entry);
        return entry;
    }

    private void DestroyVirtualGeometry(VirtualGeometryEntry entry)
    {
        if (entry.Mesh.Uploaded)
        {
            _device?.DestroyBuffer(entry.Mesh.VertexBuffer);
            _device?.DestroyBuffer(entry.Mesh.IndexBuffer);
        }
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

    private RHIAccelerationStructureHandle GetOrBuildStaticBlas(
        ulong meshId,
        uint assetGeneration,
        in GpuMeshRecord mesh,
        uint indexCount,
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

        RHIAccelerationStructureHandle handle = _rt.CreateBottomLevelAS(
            mesh.VertexBuffer,
            mesh.VertexCount,
            vertexStride,
            mesh.IndexBuffer,
            indexCount);
        _buildCount++;
        _blasCache[meshId] = new CachedBlas(handle, mesh.Version, assetGeneration, frameIndex);
        return handle;
    }

    private RHIAccelerationStructureHandle GetOrUpdateAnimatedBlas(
        RenderGraph.RenderGraphContext ctx,
        (ulong InstanceId, ulong MeshId) key,
        uint assetGeneration,
        uint deformationId,
        in DeformationFrameData deformation,
        AibouMesh meshAsset,
        in GpuMeshRecord mesh,
        uint indexCount,
        uint vertexStride,
        ulong frameIndex,
        out RHIBufferHandle posedVertexBuffer)
    {
        posedVertexBuffer = RHIBufferHandle.Invalid;
        if (_device is null)
        {
            return RHIAccelerationStructureHandle.Invalid;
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
            RHIBufferHandle vertexBuffer = _device.CreateBuffer(new RHIBufferDesc(
                (ulong)mesh.VertexCount * vertexStride,
                RHIBufferUsage.Vertex | RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst,
                RHIHeapType.Default,
                StructureStrideBytes: vertexStride,
                DebugName: $"RayTracingPose_{key.MeshId}_{key.InstanceId}"));
            if (!vertexBuffer.IsValid)
            {
                return RHIAccelerationStructureHandle.Invalid;
            }
            try
            {
                _device.UploadBufferData(vertexBuffer, posedVertices);
                RHIAccelerationStructureHandle handle = _rt.CreateBottomLevelAS(
                    vertexBuffer,
                    mesh.VertexCount,
                    vertexStride,
                    mesh.IndexBuffer,
                    indexCount);
                if (!handle.IsValid)
                {
                    _device.DestroyBuffer(vertexBuffer);
                    return RHIAccelerationStructureHandle.Invalid;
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
                _buildCount++;
                posedVertexBuffer = vertexBuffer;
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
            if (_refit is not null)
            {
                _refit.RefitBottomLevelAS(
                    ctx.CommandList,
                    cached.Handle,
                    cached.VertexBuffer,
                    mesh.VertexCount,
                    vertexStride);
                _refitCount++;
            }
            else
            {
                _rt.DestroyAccelerationStructure(cached.Handle);
                cached.Handle = _rt.CreateBottomLevelAS(
                    cached.VertexBuffer, mesh.VertexCount, vertexStride, mesh.IndexBuffer, indexCount);
                _buildCount++;
            }
            cached.PoseVersion = deformation.PoseVersion;
        }

        posedVertexBuffer = cached.VertexBuffer;
        return cached.Handle;
    }

    private void EvictStaleEntries(ulong frameIndex)
    {
        _staleStaticMeshIds.Clear();
        foreach (KeyValuePair<ulong, CachedBlas> pair in _blasCache)
        {
            if (pair.Value.LastSeenFrame != frameIndex)
            {
                _staleStaticMeshIds.Add(pair.Key);
            }
        }
        foreach (ulong meshId in _staleStaticMeshIds)
        {
            if (_blasCache.Remove(meshId, out CachedBlas entry) && entry.Handle.IsValid)
            {
                _rt.DestroyAccelerationStructure(entry.Handle);
            }
        }

        _staleAnimatedKeys.Clear();
        foreach (KeyValuePair<(ulong InstanceId, ulong MeshId), AnimatedBlasEntry> pair in _animatedBlasCache)
        {
            if (pair.Value.LastSeenFrame != frameIndex)
            {
                _staleAnimatedKeys.Add(pair.Key);
            }
        }
        foreach (var key in _staleAnimatedKeys)
        {
            if (_animatedBlasCache.Remove(key, out AnimatedBlasEntry? entry))
            {
                DestroyAnimatedBlas(entry);
            }
        }

        _staleVirtualGeometry.Clear();
        foreach (KeyValuePair<VirtualGeometryMesh, VirtualGeometryEntry> pair in _virtualGeometry)
        {
            if (pair.Value.LastSeenFrame != frameIndex)
            {
                _staleVirtualGeometry.Add(pair.Key);
            }
        }
        foreach (VirtualGeometryMesh mesh in _staleVirtualGeometry)
        {
            if (_virtualGeometry.Remove(mesh, out VirtualGeometryEntry? entry))
            {
                DestroyVirtualGeometry(entry);
            }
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
            entry.VertexBuffer = RHIBufferHandle.Invalid;
        }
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
        foreach (VirtualGeometryEntry entry in _virtualGeometry.Values)
        {
            DestroyVirtualGeometry(entry);
        }
        _virtualGeometry.Clear();
        foreach (RHIBufferHandle buffer in _recordBuffers)
        {
            if (buffer.IsValid)
            {
                _device?.DestroyBuffer(buffer);
            }
        }
        Array.Clear(_recordBuffers);
        if (_tlas.IsValid)
        {
            _rt.DestroyAccelerationStructure(_tlas);
            _tlas = RHIAccelerationStructureHandle.Invalid;
        }
    }
}
