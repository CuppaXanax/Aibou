using System.Runtime.CompilerServices;
using Aibou.Content.Assets;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Caches bottom-level acceleration structures per uploaded mesh and updates a single persistent top-level
/// acceleration structure once per frame with zero steady-state managed allocations.
/// </summary>
internal sealed class RayTracingSceneCache : IDisposable
{
    private readonly struct CachedBlas(RhiAccelerationStructureHandle handle, uint version)
    {
        public readonly RhiAccelerationStructureHandle Handle = handle;
        public readonly uint Version = version;
    }

    private readonly IRhiRayTracingCapability _rt;
    private readonly Dictionary<uint, CachedBlas> _blasCache = new();
    private readonly RhiRayTracingInstance[] _instanceScratch;
    private RhiAccelerationStructureHandle _tlas;
    private ulong _lastUpdatedFrame = ulong.MaxValue;
    private int _lastInstanceCount;
    private bool _disposed;

    public RayTracingSceneCache(IRhiRayTracingCapability rt, int maxInstances)
    {
        _rt = rt;
        int capacity = Math.Clamp(maxInstances, 64, 65535);
        _instanceScratch = new RhiRayTracingInstance[capacity];
        _tlas = _rt.CreateTopLevelAS((uint)capacity);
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

        ulong frameIndex = ctx.FrameIndex;
        if (_lastUpdatedFrame == frameIndex)
        {
            return _lastInstanceCount > 0;
        }

        _lastUpdatedFrame = frameIndex;
        var meshCache = ctx.Renderer.Uploader.MeshCache;
        Span<RenderInstance> sceneInstances = ctx.Scene.GetInstancesSpan();
        uint vertexStride = (uint)Unsafe.SizeOf<AibouVertex>();

        int count = 0;
        for (int i = 0; i < sceneInstances.Length && count < _instanceScratch.Length; i++)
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

            RhiAccelerationStructureHandle blas = GetOrBuildBlas(meshId, in mesh, vertexStride);
            if (!blas.IsValid)
            {
                continue;
            }

            _instanceScratch[count++] = new RhiRayTracingInstance
            {
                Transform = inst.WorldMatrix,
                InstanceId = inst.Id & 0x00FFFFFFu,
                InstanceMask = 0xFF,
                BlasHandle = blas
            };
        }

        _lastInstanceCount = count;
        if (count == 0)
        {
            return false;
        }

        _rt.UpdateTopLevelAS(ctx.CommandList, _tlas, _instanceScratch.AsSpan(0, count));
        return true;
    }

    private RhiAccelerationStructureHandle GetOrBuildBlas(uint meshId, in GpuMeshRecord mesh, uint vertexStride)
    {
        if (_blasCache.TryGetValue(meshId, out CachedBlas cached))
        {
            if (cached.Version == mesh.Version && cached.Handle.IsValid)
            {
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
        _blasCache[meshId] = new CachedBlas(handle, mesh.Version);
        return handle;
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
        if (_tlas.IsValid)
        {
            _rt.DestroyAccelerationStructure(_tlas);
            _tlas = RhiAccelerationStructureHandle.Invalid;
        }
    }
}
