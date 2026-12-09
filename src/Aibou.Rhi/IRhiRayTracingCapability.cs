using Aibou.Core.Math;

namespace Aibou.Rhi;

/// <summary>
/// Optional capability interface for hardware-accelerated ray tracing (DXR / VK_KHR_ray_tracing).
/// </summary>
public interface IRhiRayTracingCapability
{
    RhiAccelerationStructureHandle CreateBottomLevelAS(RhiBufferHandle vertexBuffer, uint vertexCount, uint vertexStride, RhiBufferHandle indexBuffer, uint indexCount);
    RhiAccelerationStructureHandle CreateTopLevelAS(uint maxInstances);
    void DestroyAccelerationStructure(RhiAccelerationStructureHandle handle);
}
