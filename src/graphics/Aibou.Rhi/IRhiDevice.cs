using Aibou.Core.Math;

namespace Aibou.Rhi;

public interface IRhiDevice : IDisposable
{
    string BackendName { get; }
    RhiDeviceCapabilities Capabilities { get; }
    ulong CurrentFrameIndex { get; }
    int FrameLatency { get; }

    RhiBufferHandle CreateBuffer(in RhiBufferDesc desc);
    void DestroyBuffer(RhiBufferHandle handle);
    void UploadBufferData<T>(RhiBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged;

    RhiTextureHandle CreateTexture(in RhiTextureDesc desc);
    void DestroyTexture(RhiTextureHandle handle);
    void UploadTexture2D(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height);

    /// <summary>Uploads a single mip level of a two-dimensional texture.</summary>
    /// <param name="handle">Destination texture.</param>
    /// <param name="rgbaPixels">Tightly packed texels.</param>
    /// <param name="width">Mip width.</param>
    /// <param name="height">Mip height.</param>
    /// <param name="mipLevel">Zero-based mip level.</param>
    void UploadTextureMip(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel);

    RhiPipelineHandle CreateGraphicsPipeline(RhiGraphicsPipelineDesc desc);
    RhiPipelineHandle CreateComputePipeline(RhiComputePipelineDesc desc);

    /// <summary>
    /// Creates a mesh-shader pipeline state object when <see cref="RhiDeviceCapabilities.MeshShaderTier"/> is at least <c>1</c>.
    /// </summary>
    /// <param name="desc">The mesh pipeline descriptor.</param>
    /// <returns>The created pipeline handle.</returns>
    RhiPipelineHandle CreateMeshPipeline(RhiMeshPipelineDesc desc) =>
        throw new NotSupportedException($"Backend '{BackendName}' does not support mesh shader pipelines.");

    void DestroyPipeline(RhiPipelineHandle handle);

    BindlessDescriptorIndex GetBindlessIndex(RhiBufferHandle handle);
    BindlessDescriptorIndex GetBindlessIndex(RhiTextureHandle handle);
    BindlessDescriptorIndex GetBindlessUavIndex(RhiTextureHandle handle);

    void BeginFrame();
    IRhiCommandList AcquireCommandList(RhiQueueType queueType = RhiQueueType.Graphics);
    void Submit(IRhiCommandList commandList);
    void EndFrame();
    void WaitIdle();

    void ConfigureSwapChain(nint windowHandle, uint width, uint height);
    void ResizeSwapChain(uint width, uint height);
    bool HasSwapChain { get; }
    RhiFormat BackBufferFormat { get; }
    RhiTextureHandle GetBackBufferTexture();
    void Present(bool vsync = true);

    bool TryReadbackTexture2D(RhiTextureHandle texture, Span<byte> destinationRgba, out uint width, out uint height);
    double LastGpuFrameTimeMs { get; }

    /// <summary>Gets the CPU time in milliseconds spent waiting on the GPU frame fence in the most recent <see cref="BeginFrame"/> call.</summary>
    double LastFrameFenceWaitMs { get; }

    /// <summary>Gets the named pass timestamps from the most recently completed GPU frame.</summary>
    ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings();

    /// <summary>Gets bytes uploaded during the preceding CPU frame.</summary>
    ulong LastFrameUploadBytes { get; }

    int PendingDeferredReleases { get; }
}
