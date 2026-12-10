using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Aibou.Core.Math;
using Aibou.Rhi;
using Aibou.Rhi.WebGpu;

namespace Aibou.Samples.WebDemo;

/// <summary>
/// Connects <see cref="WebGpuRhiDevice"/> directly to the browser's <c>navigator.gpu</c> WebGPU API via .NET WebAssembly JSInterop.
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed partial class BrowserWebGpuBridge : IWebGpuNativeBridge
{
    private byte[] _uploadScratch = new byte[128 * 1024];

    public string AdapterName => JsGetAdapterName();
    public bool IsSoftwareAdapter => false;

    public void CreateBuffer(uint handle, in RhiBufferDesc desc) =>
        JsCreateBuffer((int)handle, (int)desc.SizeBytes, (int)desc.Usage);

    public void DestroyBuffer(uint handle) => JsDestroyBuffer((int)handle);

    public void WriteBuffer(uint handle, ReadOnlySpan<byte> data, ulong dstOffsetBytes)
    {
        if (data.Length > _uploadScratch.Length)
            _uploadScratch = new byte[data.Length];
        data.CopyTo(_uploadScratch);
        JsWriteBuffer((int)handle, _uploadScratch, data.Length, (int)dstOffsetBytes);
    }

    public void CreateTexture(uint handle, in RhiTextureDesc desc) =>
        JsCreateTexture((int)handle, (int)desc.Width, (int)desc.Height);

    public void DestroyTexture(uint handle) => JsDestroyTexture((int)handle);

    public void WriteTexture2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) { }

    public void CreateGraphicsPipeline(uint handle, RhiGraphicsPipelineDesc desc) =>
        JsCreateGraphicsPipeline((int)handle);

    public void CreateComputePipeline(uint handle, RhiComputePipelineDesc desc) { }

    public void DestroyPipeline(uint handle) { }

    public void ConfigureSurface(string canvasId, uint width, uint height) =>
        JsConfigureSurface(canvasId, (int)width, (int)height);

    public void BeginFrame() => JsBeginFrame();

    public void RecordClearRenderTarget(uint textureHandle, Color4 color) =>
        JsRecordClear(color.R, color.G, color.B, color.A);

    public void RecordDrawIndexedInstanced(uint indexCount, uint instanceCount, uint startIndex, int baseVertex, uint startInstance) =>
        JsRecordDrawInstanced((int)indexCount, (int)instanceCount);

    public void RecordDrawIndexedIndirect(uint argsBufferHandle, uint argsOffsetBytes) { }

    public void RecordDispatch(uint x, uint y, uint z) { }

    public void SubmitAndPresent() => JsSubmitAndPresent();

    public void Dispose() { }

    [JSImport("getAdapterName", "aibouWebGpu")]
    private static partial string JsGetAdapterName();

    [JSImport("configureSurface", "aibouWebGpu")]
    private static partial void JsConfigureSurface(string canvasId, int width, int height);

    [JSImport("createBuffer", "aibouWebGpu")]
    private static partial void JsCreateBuffer(int handle, int sizeBytes, int usage);

    [JSImport("destroyBuffer", "aibouWebGpu")]
    private static partial void JsDestroyBuffer(int handle);

    [JSImport("writeBuffer", "aibouWebGpu")]
    private static partial void JsWriteBuffer(int handle, byte[] data, int byteLength, int dstOffset);

    [JSImport("createTexture", "aibouWebGpu")]
    private static partial void JsCreateTexture(int handle, int width, int height);

    [JSImport("destroyTexture", "aibouWebGpu")]
    private static partial void JsDestroyTexture(int handle);

    [JSImport("createGraphicsPipeline", "aibouWebGpu")]
    private static partial void JsCreateGraphicsPipeline(int handle);

    [JSImport("beginFrame", "aibouWebGpu")]
    private static partial void JsBeginFrame();

    [JSImport("recordClear", "aibouWebGpu")]
    private static partial void JsRecordClear(float r, float g, float b, float a);

    [JSImport("recordDrawInstanced", "aibouWebGpu")]
    private static partial void JsRecordDrawInstanced(int indexCount, int instanceCount);

    [JSImport("submitAndPresent", "aibouWebGpu")]
    private static partial void JsSubmitAndPresent();
}
