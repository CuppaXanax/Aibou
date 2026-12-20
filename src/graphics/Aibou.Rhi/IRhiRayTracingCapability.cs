using System;

namespace Aibou.Rhi;

/// <summary>
/// Defines optional device operations for creating and managing hardware ray-tracing acceleration structures.
/// </summary>
public interface IRhiRayTracingCapability
{
    /// <summary>Creates a bottom-level acceleration structure from triangle mesh buffers.</summary>
    RhiAccelerationStructureHandle CreateBottomLevelAS(RhiBufferHandle vertexBuffer, uint vertexCount, uint vertexStride, RhiBufferHandle indexBuffer, uint indexCount);

    /// <summary>Creates a top-level acceleration structure with capacity for up to <paramref name="maxInstances"/> instances.</summary>
    RhiAccelerationStructureHandle CreateTopLevelAS(uint maxInstances);

    /// <summary>Records a top-level acceleration structure build with the specified instances on <paramref name="commandList"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The supplied instance count exceeds the TLAS capacity.</exception>
    void UpdateTopLevelAS(IRhiCommandList commandList, RhiAccelerationStructureHandle tlas, ReadOnlySpan<RhiRayTracingInstance> instances);

    /// <summary>Gets the bindless shader resource descriptor index for a top-level acceleration structure.</summary>
    uint GetAccelerationStructureSrvIndex(RhiAccelerationStructureHandle handle);

    /// <summary>Destroys an acceleration structure and releases its GPU resources.</summary>
    void DestroyAccelerationStructure(RhiAccelerationStructureHandle handle);
}
