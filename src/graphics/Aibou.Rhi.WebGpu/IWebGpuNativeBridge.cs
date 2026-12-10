using Aibou.Core.Math;

namespace Aibou.Rhi.WebGpu;

/// <summary>
/// Abstracts the underlying WebGPU host binding (browser JSInterop <c>navigator.gpu</c> or native Dawn / wgpu-native) for <see cref="WebGpuRhiDevice"/>.
/// </summary>
public interface IWebGpuNativeBridge : IDisposable
{
    string AdapterName { get; }
    bool IsSoftwareAdapter { get; }

    void CreateBuffer(uint handle, in RhiBufferDesc desc);
    void DestroyBuffer(uint handle);
    void WriteBuffer(uint handle, ReadOnlySpan<byte> data, ulong dstOffsetBytes);

    void CreateTexture(uint handle, in RhiTextureDesc desc);
    void DestroyTexture(uint handle);
    void WriteTexture2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height);

    void CreateGraphicsPipeline(uint handle, RhiGraphicsPipelineDesc desc);
    void CreateComputePipeline(uint handle, RhiComputePipelineDesc desc);
    void DestroyPipeline(uint handle);

    void ConfigureSurface(string canvasId, uint width, uint height);
    void BeginFrame();
    void RecordClearRenderTarget(uint textureHandle, Color4 color);
    void RecordDrawIndexedInstanced(uint indexCount, uint instanceCount, uint startIndex, int baseVertex, uint startInstance);
    void RecordDrawIndexedIndirect(uint argsBufferHandle, uint argsOffsetBytes);
    void RecordDispatch(uint x, uint y, uint z);
    void SubmitAndPresent();
}
