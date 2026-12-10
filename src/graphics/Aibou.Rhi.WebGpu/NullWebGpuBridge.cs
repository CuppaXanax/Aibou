using Aibou.Core.Math;

namespace Aibou.Rhi.WebGpu;

/// <summary>
/// Headless command-recording implementation of <see cref="IWebGpuNativeBridge"/> for cross-platform validation and automated testing without a browser DOM.
/// </summary>
public sealed class NullWebGpuBridge : IWebGpuNativeBridge
{
    public string AdapterName => "WebGPU Headless Null Bridge";
    public bool IsSoftwareAdapter => true;

    public int BuffersCreated { get; private set; }
    public int TexturesCreated { get; private set; }
    public int PipelinesCreated { get; private set; }
    public int SubmittedFrames { get; private set; }
    public int RecordedDrawCalls { get; private set; }
    public int RecordedDispatches { get; private set; }
    public uint SurfaceWidth { get; private set; }
    public uint SurfaceHeight { get; private set; }

    public void CreateBuffer(uint handle, in RhiBufferDesc desc) => BuffersCreated++;
    public void DestroyBuffer(uint handle) { }
    public void WriteBuffer(uint handle, ReadOnlySpan<byte> data, ulong dstOffsetBytes) { }
    public void CreateTexture(uint handle, in RhiTextureDesc desc) => TexturesCreated++;
    public void DestroyTexture(uint handle) { }
    public void WriteTexture2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) { }
    public void CreateGraphicsPipeline(uint handle, RhiGraphicsPipelineDesc desc) => PipelinesCreated++;
    public void CreateComputePipeline(uint handle, RhiComputePipelineDesc desc) => PipelinesCreated++;
    public void DestroyPipeline(uint handle) { }

    public void ConfigureSurface(string canvasId, uint width, uint height)
    {
        SurfaceWidth = width;
        SurfaceHeight = height;
    }

    public void BeginFrame() { }
    public void RecordClearRenderTarget(uint textureHandle, Color4 color) { }
    public void RecordDrawIndexedInstanced(uint indexCount, uint instanceCount, uint startIndex, int baseVertex, uint startInstance) => RecordedDrawCalls++;
    public void RecordDrawIndexedIndirect(uint argsBufferHandle, uint argsOffsetBytes) => RecordedDrawCalls++;
    public void RecordDispatch(uint x, uint y, uint z) => RecordedDispatches++;
    public void SubmitAndPresent() => SubmittedFrames++;
    public void Dispose() { }
}
