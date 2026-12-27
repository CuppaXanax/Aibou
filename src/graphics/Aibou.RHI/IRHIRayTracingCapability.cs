using System;

namespace Aibou.RHI;

/// <summary>
/// Defines optional device operations for creating and managing hardware ray-tracing acceleration structures.
/// </summary>
public interface IRHIRayTracingCapability
{
    /// <summary>Creates a bottom-level acceleration structure from triangle mesh buffers.</summary>
    RHIAccelerationStructureHandle CreateBottomLevelAS(RHIBufferHandle vertexBuffer, uint vertexCount, uint vertexStride, RHIBufferHandle indexBuffer, uint indexCount);

    /// <summary>Creates a top-level acceleration structure with capacity for up to <paramref name="maxInstances"/> instances.</summary>
    RHIAccelerationStructureHandle CreateTopLevelAS(uint maxInstances);

    /// <summary>Records a top-level acceleration structure build with the specified instances on <paramref name="commandList"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The supplied instance count exceeds the TLAS capacity.</exception>
    void UpdateTopLevelAS(IRHICommandList commandList, RHIAccelerationStructureHandle tlas, ReadOnlySpan<RHIRayTracingInstance> instances);

    /// <summary>Gets the bindless shader resource descriptor index for a top-level acceleration structure.</summary>
    uint GetAccelerationStructureSrvIndex(RHIAccelerationStructureHandle handle);

    /// <summary>Destroys an acceleration structure and releases its GPU resources.</summary>
    void DestroyAccelerationStructure(RHIAccelerationStructureHandle handle);
}
