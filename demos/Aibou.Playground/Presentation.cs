using Aibou.RHI;

namespace Aibou.Playground;

// RendererSubsystem currently passes HasSwapChain as its sync policy. Keep the real
// swapchain state (including barriers), overriding only the interval at presentation.
sealed class Presentation(IRHIDevice device) : IRHIDevice
{
    public bool VSync { get; set; }
    public void Present(bool vsync = true) => device.Present(vsync: VSync && vsync);
    public bool HasSwapChain => device.HasSwapChain;
    public string BackendName => device.BackendName;
    public RHIDeviceCapabilities Capabilities => device.Capabilities;
    public ulong CurrentFrameIndex => device.CurrentFrameIndex;
    public int FrameLatency => device.FrameLatency;
    public void BeginFrame() => device.BeginFrame();
    public void EndFrame() => device.EndFrame();
    public IRHICommandList AcquireCommandList(RHIQueueType queueType = RHIQueueType.Graphics) => device.AcquireCommandList(queueType);
    public void Submit(IRHICommandList commandList) => device.Submit(commandList);
    public void WaitIdle() => device.WaitIdle();
    public void ConfigureSwapChain(nint windowHandle, uint width, uint height) => device.ConfigureSwapChain(windowHandle, width, height);
    public void ResizeSwapChain(uint width, uint height) => device.ResizeSwapChain(width, height);
    public RHIFormat BackBufferFormat => device.BackBufferFormat;
    public RHITextureHandle GetBackBufferTexture() => device.GetBackBufferTexture();
    public bool TryReadbackTexture2D(RHITextureHandle texture, Span<byte> destinationRgba, out uint width, out uint height) =>
        device.TryReadbackTexture2D(texture, destinationRgba, out width, out height);
    public RHIBufferHandle CreateBuffer(in RHIBufferDesc desc) => device.CreateBuffer(desc);
    public void DestroyBuffer(RHIBufferHandle handle) => device.DestroyBuffer(handle);
    public void UploadBufferData<T>(RHIBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged =>
        device.UploadBufferData(handle, data, dstOffsetBytes);
    public RHITextureHandle CreateTexture(in RHITextureDesc desc) => device.CreateTexture(desc);
    public void DestroyTexture(RHITextureHandle handle) => device.DestroyTexture(handle);
    public void UploadTexture2D(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) =>
        device.UploadTexture2D(handle, rgbaPixels, width, height);
    public void UploadTextureRegion2D(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width,
        uint height, uint sourceRowStrideBytes = 0) => device.UploadTextureRegion2D(handle, rgbaPixels, x, y, width, height, sourceRowStrideBytes);
    public void UploadTextureMip(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel) =>
        device.UploadTextureMip(handle, rgbaPixels, width, height, mipLevel);
    public RHIPipelineHandle CreateGraphicsPipeline(RHIGraphicsPipelineDesc desc) => device.CreateGraphicsPipeline(desc);
    public RHIPipelineHandle CreateComputePipeline(RHIComputePipelineDesc desc) => device.CreateComputePipeline(desc);
    public RHIPipelineHandle CreateMeshPipeline(RHIMeshPipelineDesc desc) => device.CreateMeshPipeline(desc);
    public void DestroyPipeline(RHIPipelineHandle handle) => device.DestroyPipeline(handle);
    public BindlessDescriptorIndex GetBindlessIndex(RHIBufferHandle handle) => device.GetBindlessIndex(handle);
    public BindlessDescriptorIndex GetBindlessIndex(RHITextureHandle handle) => device.GetBindlessIndex(handle);
    public BindlessDescriptorIndex GetBindlessUavIndex(RHITextureHandle handle) => device.GetBindlessUavIndex(handle);
    public double LastGpuFrameTimeMs => device.LastGpuFrameTimeMs;
    public double LastFrameFenceWaitMs => device.LastFrameFenceWaitMs;
    public ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings() => device.GetLastGpuPassTimings();
    public ulong LastFrameUploadBytes => device.LastFrameUploadBytes;
    public int PendingDeferredReleases => device.PendingDeferredReleases;
    public void Dispose() { } // The host owns the underlying device.
}
