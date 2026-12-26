using Aibou.Core.Math;

namespace Aibou.Rhi;

/// <summary>
/// Owns GPU resources and frame submission for one rendering backend. Handles are scoped to this device; destroy calls invalidate them immediately, while a backend may defer native release until queued GPU work completes.
/// </summary>
public interface IRhiDevice : IDisposable
{
    /// <summary>Gets the backend identifier used for diagnostics.</summary>
    string BackendName { get; }
    /// <summary>Gets the hardware and backend capabilities used to select supported rendering paths.</summary>
    RhiDeviceCapabilities Capabilities { get; }
    /// <summary>Gets the typed shader target selected for this device.</summary>
    RhiShaderTarget ShaderTarget => Capabilities.ShaderTarget;
    /// <summary>Gets the zero-based frame index most recently begun by this device.</summary>
    ulong CurrentFrameIndex { get; }
    /// <summary>Gets the number of frames the backend may have in flight.</summary>
    int FrameLatency { get; }

    /// <summary>Creates a GPU buffer described by <paramref name="desc"/> and returns a handle owned by this device.</summary>
    RhiBufferHandle CreateBuffer(in RhiBufferDesc desc);
    /// <summary>Invalidates the device-side buffer handle and delegates native resource lifetime to the backend, which may defer release while submitted work uses it.</summary>
    void DestroyBuffer(RhiBufferHandle handle);
    /// <summary>Uploads the supplied unmanaged elements to a GPU buffer at a byte offset.</summary>
    /// <param name="handle">Destination buffer created by this device.</param>
    /// <param name="data">Contiguous source elements to upload.</param>
    /// <param name="dstOffsetBytes">Destination offset in bytes.</param>
    void UploadBufferData<T>(RhiBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged;
    /// <summary>Copies bytes from a persistently mapped readback buffer after the owning frame has completed.</summary>
    /// <remarks>This method does not wait for GPU completion. The caller must ensure submitted writes are complete.</remarks>
    bool TryCopyReadbackBuffer(RhiBufferHandle handle, Span<byte> destination, ulong sourceOffsetBytes = 0) => false;

    /// <summary>Creates a GPU texture described by <paramref name="desc"/> and returns a handle owned by this device.</summary>
    RhiTextureHandle CreateTexture(in RhiTextureDesc desc);
    /// <summary>Invalidates the device-side texture handle and delegates native resource lifetime to the backend, which may defer release while submitted work uses it.</summary>
    void DestroyTexture(RhiTextureHandle handle);
    /// <summary>Uploads tightly packed RGBA8 pixels to mip level 0 of a 2D texture.</summary>
    /// <param name="handle">Destination texture created by this device.</param>
    /// <param name="rgbaPixels">Source bytes in row-major RGBA order.</param>
    /// <param name="width">Source width in texels.</param>
    /// <param name="height">Source height in texels.</param>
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
    /// <summary>Submits texture uploads queued during the current frame before subsequent commands consume them.</summary>
    void FlushTextureUploads() { }

    /// <summary>Uploads tightly packed 4x4 block data to one mip of a BC-compressed 2D texture.</summary>
    /// <param name="handle">Destination texture created with a BC format.</param>
    /// <param name="blocks">Compressed block bytes in row-major block order.</param>
    /// <param name="width">Mip width in texels.</param>
    /// <param name="height">Mip height in texels.</param>
    /// <param name="mipLevel">Zero-based mip level.</param>
    void UploadCompressedTextureMip(
        RhiTextureHandle handle,
        ReadOnlySpan<byte> blocks,
        uint width,
        uint height,
        uint mipLevel) =>
        throw new NotSupportedException($"Backend '{BackendName}' does not support BC texture uploads.");

    /// <summary>Creates a graphics pipeline from shader bytecode and fixed-function state in <paramref name="desc"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The color target count exceeds <see cref="RhiDeviceCapabilities.MaxColorAttachments"/>.</exception>
    RhiPipelineHandle CreateGraphicsPipeline(RhiGraphicsPipelineDesc desc);
    /// <summary>Creates a compute pipeline from shader bytecode and bindings in <paramref name="desc"/>.</summary>
    RhiPipelineHandle CreateComputePipeline(RhiComputePipelineDesc desc);

    /// <summary>
    /// Creates a mesh-shader pipeline state object when <see cref="RhiDeviceCapabilities.MeshShaderTier"/> is at least <c>1</c>.
    /// </summary>
    /// <param name="desc">The mesh pipeline descriptor.</param>
    /// <returns>The created pipeline handle.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The color target count exceeds <see cref="RhiDeviceCapabilities.MaxColorAttachments"/>.</exception>
    RhiPipelineHandle CreateMeshPipeline(RhiMeshPipelineDesc desc) =>
        throw new NotSupportedException($"Backend '{BackendName}' does not support mesh shader pipelines.");

    /// <summary>Invalidates the device-side pipeline handle and delegates native state lifetime to the backend, which may defer release while submitted work uses it.</summary>
    void DestroyPipeline(RhiPipelineHandle handle);

    /// <summary>Gets the bindless shader-resource descriptor index for a buffer created by this device.</summary>
    BindlessDescriptorIndex GetBindlessIndex(RhiBufferHandle handle);
    /// <summary>Gets the bindless shader-resource descriptor index for a texture created by this device.</summary>
    BindlessDescriptorIndex GetBindlessIndex(RhiTextureHandle handle);
    /// <summary>Gets the bindless unordered-access descriptor index for a texture created by this device.</summary>
    BindlessDescriptorIndex GetBindlessUavIndex(RhiTextureHandle handle);

    /// <summary>Begins a new frame and prepares backend frame-scoped state; GPU synchronization behavior is backend-dependent.</summary>
    void BeginFrame();
    /// <summary>Acquires a command list for recording work on the requested queue.</summary>
    IRhiCommandList AcquireCommandList(RhiQueueType queueType = RhiQueueType.Graphics);
    /// <summary>Hands the recorded command list to the backend for processing; whether that processing executes GPU work depends on the backend.</summary>
    void Submit(IRhiCommandList commandList);
    /// <summary>Signals frame completion to the backend when explicit frame closure is supported; some backends treat this as a no-op.</summary>
    void EndFrame();
    /// <summary>
    /// Attempts to synchronously copy mip level 0 of a <see cref="RhiFormat.R16G16B16A16_Float"/> texture into tightly packed,
    /// row-major RGBA <see cref="Half"/> elements without conversion or clamping.
    /// </summary>
    /// <remarks>
    /// The texture must include <see cref="RhiTextureUsage.CopySrc"/>. Call after submitting work and ending the frame;
    /// implementations transition the texture to a copy-readable state and restore its previous state.
    /// </remarks>
    /// <param name="texture">The texture to read back.</param>
    /// <param name="destinationRgba">Caller-owned storage for at least <c>width * height * 4</c> half values.</param>
    /// <param name="width">Receives the texture width when the handle is valid.</param>
    /// <param name="height">Receives the texture height when the handle is valid.</param>
    /// <returns><see langword="true"/> when the supported texture was copied successfully; otherwise <see langword="false"/>.</returns>
    bool TryReadbackRgba16Float(RhiTextureHandle texture, Span<Half> destinationRgba, out uint width, out uint height)
    {
        width = 0;
        height = 0;
        return false;
    }
    /// <summary>Waits for submitted GPU work when the backend exposes a synchronous idle wait; a backend without one may return immediately.</summary>
    void WaitIdle();

    /// <summary>Creates or configures the swap chain for the window and its initial dimensions.</summary>
    void ConfigureSwapChain(nint windowHandle, uint width, uint height);
    /// <summary>Creates or configures a swap chain, negotiating the requested signal against the presentation surface.</summary>
    /// <returns>The signal actually selected by the backend, which may be an SDR fallback.</returns>
    RhiDisplayOutputMode ConfigureSwapChain(
        nint windowHandle,
        uint width,
        uint height,
        RhiDisplayOutputMode requestedOutputMode)
    {
        ConfigureSwapChain(windowHandle, width, height);
        return RhiDisplayOutputMode.SdrSrgb;
    }
    /// <summary>Resizes the swap-chain buffers to the new pixel dimensions.</summary>
    void ResizeSwapChain(uint width, uint height);
    /// <summary>Reports whether a window swap chain is configured for presentation.</summary>
    bool HasSwapChain { get; }
    /// <summary>Gets the back buffer format.</summary>
    RhiFormat BackBufferFormat { get; }
    /// <summary>Gets the output signal selected for the configured presentation surface.</summary>
    RhiDisplayOutputMode ActualDisplayOutputMode => RhiDisplayOutputMode.SdrSrgb;
    /// <summary>Gets the signal modes supported by the configured presentation surface.</summary>
    RhiDisplayOutputCapabilities DisplayOutputCapabilities =>
        new(supportsSdrSrgb: true, supportsHdr10Pq: false, supportsScRgb: false);
    /// <summary>Gets the current back-buffer texture handle; valid only while its swap chain remains configured.</summary>
    RhiTextureHandle GetBackBufferTexture();
    /// <summary>Requests presentation of the current back buffer; vertical-sync behavior depends on the backend, which may ignore <paramref name="vsync"/>.</summary>
    void Present(bool vsync = true);

    /// <summary>Attempts to synchronously copy a 2D texture into caller-owned RGBA8 storage.</summary>
    bool TryReadbackTexture2D(RhiTextureHandle texture, Span<byte> destinationRgba, out uint width, out uint height);
    /// <summary>Gets the latest completed GPU frame duration in milliseconds, or zero when unavailable.</summary>
    double LastGpuFrameTimeMs { get; }

    /// <summary>Gets the CPU time in milliseconds spent waiting on the GPU frame fence in the most recent <see cref="BeginFrame"/> call.</summary>
    double LastFrameFenceWaitMs { get; }

    /// <summary>Gets the named pass timestamps from the most recently completed GPU frame.</summary>
    ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings();

    /// <summary>Reports whether GPU timestamp queries are supported on <paramref name="queueType"/> for this device.</summary>
    bool SupportsTimestamps(RhiQueueType queueType) => false;

    /// <summary>Gets bytes uploaded during the preceding CPU frame.</summary>
    ulong LastFrameUploadBytes { get; }

    /// <summary>Gets the pending deferred releases.</summary>
    int PendingDeferredReleases { get; }

    /// <summary>Reports whether independent compute work can run on a native queue separate from graphics.</summary>
    bool SupportsAsyncCompute => false;

    /// <summary>Reports whether this backend can record distinct native command lists concurrently on worker threads.</summary>
    bool SupportsParallelCommandRecording => false;

    /// <summary>
    /// Inserts a GPU-side dependency from one queue to another. Backends without a separate compute queue
    /// may leave this as a no-op because their queues are already ordered.
    /// </summary>
    void SynchronizeQueues(RhiQueueType producer, RhiQueueType consumer)
    {
        if (producer != consumer && SupportsAsyncCompute)
        {
            throw new NotSupportedException($"Backend '{BackendName}' does not expose cross-queue synchronization.");
        }
    }
}
