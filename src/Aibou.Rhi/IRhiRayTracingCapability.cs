using Aibou.Core.Math;

namespace Aibou.Rhi;

/// <summary>
/// Defines optional device operations for creating and managing hardware ray-tracing acceleration structures.
/// </summary>
public interface IRhiRayTracingCapability
{
    RhiAccelerationStructureHandle CreateBottomLevelAS(RhiBufferHandle vertexBuffer, uint vertexCount, uint vertexStride, RhiBufferHandle indexBuffer, uint indexCount);
    RhiAccelerationStructureHandle CreateTopLevelAS(uint maxInstances);
    void DestroyAccelerationStructure(RhiAccelerationStructureHandle handle);
}
