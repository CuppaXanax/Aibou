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
    /// <summary>Performs the write buffer operation.</summary>
    void WriteBuffer(uint handle, ReadOnlySpan<byte> data, ulong dstOffsetBytes);

    /// <summary>Creates texture.</summary>
    void CreateTexture(uint handle, in RhiTextureDesc desc);
    /// <summary>Destroys texture.</summary>
    void DestroyTexture(uint handle);
    /// <summary>Performs the write texture 2D operation.</summary>
    void WriteTexture2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height);
    /// <summary>Uploads a sub-rectangle of pixel data into mip level 0 of a two-dimensional texture.</summary>
    void WriteTextureRegion2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0);
    /// <summary>Performs the write texture mip operation.</summary>
    void WriteTextureMip(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel);

    /// <summary>Creates graphics pipeline.</summary>
    void CreateGraphicsPipeline(uint handle, RhiGraphicsPipelineDesc desc);
    /// <summary>Creates compute pipeline.</summary>
    void CreateComputePipeline(uint handle, RhiComputePipelineDesc desc);
    /// <summary>Destroys pipeline.</summary>
    void DestroyPipeline(uint handle);

    /// <summary>Performs the configure surface operation.</summary>
    void ConfigureSurface(string canvasId, uint width, uint height);
    /// <summary>Performs the begin frame operation.</summary>
    void BeginFrame();
    /// <summary>Performs the submit command stream operation.</summary>
    void SubmitCommandStream(ReadOnlySpan<byte> commandStream);
    /// <summary>Performs the submit and present operation.</summary>
    void SubmitAndPresent();
}
