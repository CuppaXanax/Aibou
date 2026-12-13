using Aibou.Core.Math;

namespace Aibou.Rhi;

/// <summary>
/// Defines optional device operations for creating and managing hardware ray-tracing acceleration structures.
/// </summary>
public interface IRhiRayTracingCapability
{
    /// <summary>Creates bottom level as.</summary>
    RhiAccelerationStructureHandle CreateBottomLevelAS(RhiBufferHandle vertexBuffer, uint vertexCount, uint vertexStride, RhiBufferHandle indexBuffer, uint indexCount);
    /// <summary>Creates top level as.</summary>
    RhiAccelerationStructureHandle CreateTopLevelAS(uint maxInstances);
    /// <summary>Destroys acceleration structure.</summary>
    void DestroyAccelerationStructure(RhiAccelerationStructureHandle handle);
}
