using Aibou.Rhi;

namespace Aibou.Playground;

// RendererSubsystem currently passes HasSwapChain as its sync policy. Keep the real
// swapchain state (including barriers), overriding only the interval at presentation.
sealed class Presentation(IRhiDevice device) : IRhiDevice
{
    public bool VSync { get; set; }
    public void Present(bool vsync = true) => device.Present(vsync: VSync && vsync);
    public bool HasSwapChain => device.HasSwapChain;
    public string BackendName => device.BackendName;
    public RhiDeviceCapabilities Capabilities => device.Capabilities;
    public ulong CurrentFrameIndex => device.CurrentFrameIndex;
    public int FrameLatency => device.FrameLatency;
    public void BeginFrame() => device.BeginFrame();
    public void EndFrame() => device.EndFrame();
    public IRhiCommandList AcquireCommandList(RhiQueueType queueType = RhiQueueType.Graphics) => device.AcquireCommandList(queueType);
    public void Submit(IRhiCommandList commandList) => device.Submit(commandList);
    public void WaitIdle() => device.WaitIdle();
    public void ConfigureSwapChain(nint windowHandle, uint width, uint height) => device.ConfigureSwapChain(windowHandle, width, height);
    public void ResizeSwapChain(uint width, uint height) => device.ResizeSwapChain(width, height);
    public RhiFormat BackBufferFormat => device.BackBufferFormat;
    public RhiTextureHandle GetBackBufferTexture() => device.GetBackBufferTexture();
    public bool TryReadbackTexture2D(RhiTextureHandle texture, Span<byte> destinationRgba, out uint width, out uint height) =>
        device.TryReadbackTexture2D(texture, destinationRgba, out width, out height);
    public RhiBufferHandle CreateBuffer(in RhiBufferDesc desc) => device.CreateBuffer(desc);
    public void DestroyBuffer(RhiBufferHandle handle) => device.DestroyBuffer(handle);
    public void UploadBufferData<T>(RhiBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged =>
        device.UploadBufferData(handle, data, dstOffsetBytes);
    public RhiTextureHandle CreateTexture(in RhiTextureDesc desc) => device.CreateTexture(desc);
    public void DestroyTexture(RhiTextureHandle handle) => device.DestroyTexture(handle);
    public void UploadTexture2D(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) =>
        device.UploadTexture2D(handle, rgbaPixels, width, height);
    public void UploadTextureRegion2D(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width,
        uint height, uint sourceRowStrideBytes = 0) => device.UploadTextureRegion2D(handle, rgbaPixels, x, y, width, height, sourceRowStrideBytes);
    public void UploadTextureMip(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel) =>
        device.UploadTextureMip(handle, rgbaPixels, width, height, mipLevel);
    public RhiPipelineHandle CreateGraphicsPipeline(RhiGraphicsPipelineDesc desc) => device.CreateGraphicsPipeline(desc);
    public RhiPipelineHandle CreateComputePipeline(RhiComputePipelineDesc desc) => device.CreateComputePipeline(desc);
    public RhiPipelineHandle CreateMeshPipeline(RhiMeshPipelineDesc desc) => device.CreateMeshPipeline(desc);
    public void DestroyPipeline(RhiPipelineHandle handle) => device.DestroyPipeline(handle);
    public BindlessDescriptorIndex GetBindlessIndex(RhiBufferHandle handle) => device.GetBindlessIndex(handle);
    public BindlessDescriptorIndex GetBindlessIndex(RhiTextureHandle handle) => device.GetBindlessIndex(handle);
    public BindlessDescriptorIndex GetBindlessUavIndex(RhiTextureHandle handle) => device.GetBindlessUavIndex(handle);
    public double LastGpuFrameTimeMs => device.LastGpuFrameTimeMs;
    public double LastFrameFenceWaitMs => device.LastFrameFenceWaitMs;
    public ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings() => device.GetLastGpuPassTimings();
    public ulong LastFrameUploadBytes => device.LastFrameUploadBytes;
    public int PendingDeferredReleases => device.PendingDeferredReleases;
    public void Dispose() { } // The host owns the underlying device.
}
