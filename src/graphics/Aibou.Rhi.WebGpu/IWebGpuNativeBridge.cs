using Aibou.Core.Math;

namespace Aibou.Rhi.WebGpu;

/// <summary>
/// Abstracts the underlying WebGPU host binding (browser JSInterop <c>navigator.gpu</c> or headless test bridge) for <see cref="WebGpuRhiDevice"/>.
/// </summary>
public interface IWebGpuNativeBridge : IDisposable
{
    /// <summary>Gets the adapter name.</summary>
    string AdapterName { get; }
    /// <summary>Gets the is software adapter.</summary>
    bool IsSoftwareAdapter { get; }
    /// <summary>Gets the preferred canvas format.</summary>
    RhiFormat PreferredCanvasFormat { get; }
    /// <summary>Gets whether the requested WebGPU device supports BC-compressed textures.</summary>
    bool SupportsTextureCompressionBc => false;

    /// <summary>Creates buffer.</summary>
    void CreateBuffer(uint handle, in RhiBufferDesc desc);
    /// <summary>Destroys buffer.</summary>
    void DestroyBuffer(uint handle);
    /// <summary>Writes the supplied bytes to a buffer at the specified byte offset.</summary>
    void WriteBuffer(uint handle, ReadOnlySpan<byte> data, ulong dstOffsetBytes);

    /// <summary>Creates texture.</summary>
    void CreateTexture(uint handle, in RhiTextureDesc desc);
    /// <summary>Destroys texture.</summary>
    void DestroyTexture(uint handle);
    /// <summary>Uploads RGBA pixel data to mip level 0 of a two-dimensional texture.</summary>
    void WriteTexture2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height);
    /// <summary>Uploads a sub-rectangle of pixel data into mip level 0 of a two-dimensional texture.</summary>
    void WriteTextureRegion2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0);
    /// <summary>Uploads RGBA pixel data to the specified texture mip level.</summary>
    void WriteTextureMip(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel);

    /// <summary>Creates graphics pipeline.</summary>
    void CreateGraphicsPipeline(uint handle, RhiGraphicsPipelineDesc desc);
    /// <summary>Creates compute pipeline.</summary>
    void CreateComputePipeline(uint handle, RhiComputePipelineDesc desc);
    /// <summary>Destroys pipeline.</summary>
    void DestroyPipeline(uint handle);

    /// <summary>Configures the rendering surface for the requested window and dimensions.</summary>
    void ConfigureSurface(string canvasId, uint width, uint height);
    /// <summary>Notifies the host bridge that the device is beginning a frame.</summary>
    void BeginFrame();
    /// <summary>Processes the encoded command stream; a browser bridge forwards it for GPU execution, while a headless bridge may decode it for validation only.</summary>
    void SubmitCommandStream(ReadOnlySpan<byte> commandStream);
    /// <summary>Completes the bridge's frame submission/presentation step; headless implementations may only record that the step occurred.</summary>
    void SubmitAndPresent();
}
