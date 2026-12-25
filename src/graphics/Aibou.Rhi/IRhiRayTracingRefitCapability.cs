namespace Aibou.Rhi;

/// <summary>Optional in-place updates of triangle geometry without changing its index topology.</summary>
public interface IRhiRayTracingRefitCapability : IRhiRayTracingCapability
{
    /// <summary>
    /// Records a refit using the original index buffer, vertex count and stride. The new vertex buffer
    /// must remain alive until the command list completes. Update the owning TLAS before tracing.
    /// </summary>
    void RefitBottomLevelAS(
        IRhiCommandList commandList,
        RhiAccelerationStructureHandle blas,
        RhiBufferHandle vertexBuffer,
        uint vertexCount,
        uint vertexStride);
}
