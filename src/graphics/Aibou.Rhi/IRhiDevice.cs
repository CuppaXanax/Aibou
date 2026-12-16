using Aibou.Core.Math;

namespace Aibou.Rhi;

/// <summary>Defines the contract for RHI device operations.</summary>
public interface IRhiDevice : IDisposable
{
    /// <summary>Gets the backend name.</summary>
    string BackendName { get; }
    /// <summary>Gets the capabilities.</summary>
    RhiDeviceCapabilities Capabilities { get; }
    /// <summary>Gets the typed shader target selected for this device.</summary>
    RhiShaderTarget ShaderTarget => Capabilities.ShaderTarget;
    /// <summary>Gets the current frame index.</summary>
    ulong CurrentFrameIndex { get; }
    /// <summary>Gets the frame latency.</summary>
    int FrameLatency { get; }

    /// <summary>Creates buffer.</summary>
    RhiBufferHandle CreateBuffer(in RhiBufferDesc desc);
    /// <summary>Destroys buffer.</summary>
    void DestroyBuffer(RhiBufferHandle handle);
    /// <summary>Performs the upload buffer data operation.</summary>
    void UploadBufferData<T>(RhiBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged;

    /// <summary>Creates texture.</summary>
    RhiTextureHandle CreateTexture(in RhiTextureDesc desc);
    /// <summary>Destroys texture.</summary>
    void DestroyTexture(RhiTextureHandle handle);
    /// <summary>Performs the upload texture 2D operation.</summary>
    void UploadTexture2D(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height);

    /// <summary>Uploads a sub-rectangle of pixel data into mip level 0 of a two-dimensional texture.</summary>
    /// <param name="handle">Destination texture.</param>
    /// <param name="rgbaPixels">Pixel bytes starting at the top-left corner of the region.</param>
    /// <param name="x">Destination X offset in texels.</param>
    /// <param name="y">Destination Y offset in texels.</param>
    /// <param name="width">Region width in texels.</param>
    /// <param name="height">Region height in texels.</param>
    /// <param name="sourceRowStrideBytes">Row stride of <paramref name="rgbaPixels"/> in bytes, or <c>0</c> for tightly packed rows.</param>
    void UploadTextureRegion2D(
        RhiTextureHandle handle,
        ReadOnlySpan<byte> rgbaPixels,
        uint x,
        uint y,
        uint width,
        uint height,
        uint sourceRowStrideBytes = 0);

    /// <summary>Uploads a single mip level of a two-dimensional texture.</summary>
    /// <param name="handle">Destination texture.</param>
    /// <param name="rgbaPixels">Tightly packed texels.</param>
    /// <param name="width">Mip width.</param>
    /// <param name="height">Mip height.</param>
    /// <param name="mipLevel">Zero-based mip level.</param>
    void UploadTextureMip(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel);

    /// <summary>Creates graphics pipeline.</summary>
    RhiPipelineHandle CreateGraphicsPipeline(RhiGraphicsPipelineDesc desc);
    /// <summary>Creates compute pipeline.</summary>
    RhiPipelineHandle CreateComputePipeline(RhiComputePipelineDesc desc);

    /// <summary>
    /// Creates a mesh-shader pipeline state object when <see cref="RhiDeviceCapabilities.MeshShaderTier"/> is at least <c>1</c>.
    /// </summary>
    /// <param name="desc">The mesh pipeline descriptor.</param>
    /// <returns>The created pipeline handle.</returns>
    RhiPipelineHandle CreateMeshPipeline(RhiMeshPipelineDesc desc) =>
        throw new NotSupportedException($"Backend '{BackendName}' does not support mesh shader pipelines.");

    /// <summary>Destroys pipeline.</summary>
    void DestroyPipeline(RhiPipelineHandle handle);

    /// <summary>Gets the bindless index.</summary>
    BindlessDescriptorIndex GetBindlessIndex(RhiBufferHandle handle);
    /// <summary>Gets the bindless index.</summary>
    BindlessDescriptorIndex GetBindlessIndex(RhiTextureHandle handle);
    /// <summary>Gets the bindless UAV index.</summary>
    BindlessDescriptorIndex GetBindlessUavIndex(RhiTextureHandle handle);

    /// <summary>Performs the begin frame operation.</summary>
    void BeginFrame();
    /// <summary>Performs the acquire command list operation.</summary>
    IRhiCommandList AcquireCommandList(RhiQueueType queueType = RhiQueueType.Graphics);
    /// <summary>Performs the submit operation.</summary>
    void Submit(IRhiCommandList commandList);
    /// <summary>Performs the end frame operation.</summary>
    void EndFrame();
    /// <summary>Performs the wait idle operation.</summary>
    void WaitIdle();

    /// <summary>Performs the configure swap chain operation.</summary>
    void ConfigureSwapChain(nint windowHandle, uint width, uint height);
    /// <summary>Performs the resize swap chain operation.</summary>
    void ResizeSwapChain(uint width, uint height);
    /// <summary>Gets the has swap chain.</summary>
    bool HasSwapChain { get; }
    /// <summary>Gets the back buffer format.</summary>
    RhiFormat BackBufferFormat { get; }
    /// <summary>Gets the back buffer texture.</summary>
    RhiTextureHandle GetBackBufferTexture();
    /// <summary>Performs the present operation.</summary>
    void Present(bool vsync = true);

    /// <summary>Attempts to readback texture 2D.</summary>
    bool TryReadbackTexture2D(RhiTextureHandle texture, Span<byte> destinationRgba, out uint width, out uint height);
    /// <summary>Gets the last GPU frame time ms.</summary>
    double LastGpuFrameTimeMs { get; }

    /// <summary>Gets the CPU time in milliseconds spent waiting on the GPU frame fence in the most recent <see cref="BeginFrame"/> call.</summary>
    double LastFrameFenceWaitMs { get; }

    /// <summary>Gets the named pass timestamps from the most recently completed GPU frame.</summary>
    ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings();

    /// <summary>Gets bytes uploaded during the preceding CPU frame.</summary>
    ulong LastFrameUploadBytes { get; }

    /// <summary>Gets the pending deferred releases.</summary>
    int PendingDeferredReleases { get; }
}
