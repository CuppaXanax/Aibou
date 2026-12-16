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

    /// <summary>Creates buffer.</summary>
    void CreateBuffer(uint handle, in RhiBufferDesc desc);
    /// <summary>Destroys buffer.</summary>
    void DestroyBuffer(uint handle);
    /// <summary>Writes a buffer resource declaration to the generated shader source.</summary>
    void WriteBuffer(uint handle, ReadOnlySpan<byte> data, ulong dstOffsetBytes);

    /// <summary>Creates texture.</summary>
    void CreateTexture(uint handle, in RhiTextureDesc desc);
    /// <summary>Destroys texture.</summary>
    void DestroyTexture(uint handle);
    /// <summary>Writes a two-dimensional texture declaration to the generated shader source.</summary>
    void WriteTexture2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height);
    /// <summary>Uploads a sub-rectangle of pixel data into mip level 0 of a two-dimensional texture.</summary>
    void WriteTextureRegion2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0);
    /// <summary>Writes a texture mip-level declaration to the generated shader source.</summary>
    void WriteTextureMip(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel);

    /// <summary>Creates graphics pipeline.</summary>
    void CreateGraphicsPipeline(uint handle, RhiGraphicsPipelineDesc desc);
    /// <summary>Creates compute pipeline.</summary>
    void CreateComputePipeline(uint handle, RhiComputePipelineDesc desc);
    /// <summary>Destroys pipeline.</summary>
    void DestroyPipeline(uint handle);

    /// <summary>Configures the rendering surface for the requested window and dimensions.</summary>
    void ConfigureSurface(string canvasId, uint width, uint height);
    /// <summary>Begins a frame and waits for the frame resources that are safe to reuse.</summary>
    void BeginFrame();
    /// <summary>Submits the recorded command stream to the GPU queue.</summary>
    void SubmitCommandStream(ReadOnlySpan<byte> commandStream);
    /// <summary>Submits the recorded GPU work and presents the completed frame.</summary>
    void SubmitAndPresent();
}
