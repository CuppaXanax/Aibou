using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text;

namespace Aibou.Rhi.WebGpu;

/// <summary>
/// Connects <see cref="WebGpuRhiDevice"/> directly to the browser's <c>navigator.gpu</c> WebGPU API via .NET WebAssembly JSInterop.
/// </summary>
[SupportedOSPlatform("browser")]
public sealed partial class BrowserWebGpuBridge : IWebGpuNativeBridge
{
    public string AdapterName => JsGetAdapterName();
    public bool IsSoftwareAdapter => false;

    public RhiFormat PreferredCanvasFormat =>
        JsGetPreferredCanvasFormat() == "rgba8unorm"
            ? RhiFormat.R8G8B8A8_UNorm
            : RhiFormat.B8G8R8A8_UNorm;

    public void CreateBuffer(uint handle, in RhiBufferDesc desc) =>
        JsCreateBuffer((int)handle, (int)desc.SizeBytes, (int)desc.Usage);

    public void DestroyBuffer(uint handle) => JsDestroyBuffer((int)handle);

    public void WriteBuffer(uint handle, ReadOnlySpan<byte> data, ulong dstOffsetBytes)
    {
        if (data.IsEmpty) return;
        Span<byte> view = MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(data), data.Length);
        JsWriteBuffer((int)handle, view, (int)dstOffsetBytes);
    }

    public void CreateTexture(uint handle, in RhiTextureDesc desc) =>
        JsCreateTexture((int)handle, (int)desc.Width, (int)desc.Height, (int)desc.Format, (int)desc.Usage);

    public void DestroyTexture(uint handle) => JsDestroyTexture((int)handle);

    public void WriteTexture2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height)
    {
        if (rgbaPixels.IsEmpty) return;
        Span<byte> view = MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(rgbaPixels), rgbaPixels.Length);
        JsWriteTexture2D((int)handle, view, (int)width, (int)height);
    }

    public void CreateGraphicsPipeline(uint handle, RhiGraphicsPipelineDesc desc)
    {
        string wgsl = desc.VertexShaderBytecode.Length > 0
            ? Encoding.UTF8.GetString(desc.VertexShaderBytecode.Span)
            : string.Empty;

        int colorFormat0 = desc.ColorTargetFormats.Length > 0 ? (int)desc.ColorTargetFormats[0] : (int)RhiFormat.Unknown;
        int colorFormat1 = desc.ColorTargetFormats.Length > 1 ? (int)desc.ColorTargetFormats[1] : (int)RhiFormat.Unknown;
        int colorFormat2 = desc.ColorTargetFormats.Length > 2 ? (int)desc.ColorTargetFormats[2] : (int)RhiFormat.Unknown;
        int colorFormat3 = desc.ColorTargetFormats.Length > 3 ? (int)desc.ColorTargetFormats[3] : (int)RhiFormat.Unknown;
        int stencilFlags = desc.Stencil.Enabled
            ? (1
                | (((int)desc.Stencil.Compare & 0xF) << 1)
                | (((int)desc.Stencil.PassOp & 0xF) << 5)
                | (((int)desc.Stencil.FailOp & 0xF) << 9)
                | (((int)desc.Stencil.DepthFailOp & 0xF) << 13))
            : 0;
        int stencilMasks = (desc.Stencil.ReadMask & 0xFF) | ((desc.Stencil.WriteMask & 0xFF) << 8);

        int vertexLayoutId = desc.VertexLayout.Length >= 6 ? 2 : desc.VertexLayout.Length == 3 ? 3 : desc.VertexLayout.Length > 0 ? 1 : 0;

        JsCreateGraphicsPipeline(
            (int)handle,
            wgsl,
            desc.VertexEntryPoint,
            desc.PixelEntryPoint,
            vertexLayoutId,
            colorFormat0,
            colorFormat1,
            colorFormat2,
            colorFormat3,
            (int)desc.DepthTargetFormat,
            (int)desc.CullMode,
            (int)desc.BlendMode,
            (int)desc.DepthMode,
            stencilFlags,
            stencilMasks,
            desc.ColorWriteEnabled ? 1 : 0,
            (int)desc.BindingModel);
    }

    public void CreateComputePipeline(uint handle, RhiComputePipelineDesc desc)
    {
        string wgsl = desc.ComputeShaderBytecode.Length > 0
            ? Encoding.UTF8.GetString(desc.ComputeShaderBytecode.Span)
            : string.Empty;
        JsCreateComputePipeline((int)handle, wgsl, desc.EntryPoint);
    }

    public void DestroyPipeline(uint handle) => JsDestroyPipeline((int)handle);

    public void ConfigureSurface(string canvasId, uint width, uint height) =>
        JsConfigureSurface(canvasId, (int)width, (int)height);

    public void BeginFrame() => JsBeginFrame();

    public void SubmitCommandStream(ReadOnlySpan<byte> commandStream)
    {
        if (commandStream.IsEmpty) return;
        Span<byte> view = MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(commandStream), commandStream.Length);
        JsSubmitCommandStream(view);
    }

    public void SubmitAndPresent() => JsSubmitAndPresent();

    public void Dispose() { }

    [JSImport("getAdapterName", "aibouWebGpu")]
    private static partial string JsGetAdapterName();

    [JSImport("getPreferredCanvasFormat", "aibouWebGpu")]
    private static partial string JsGetPreferredCanvasFormat();

    [JSImport("configureSurface", "aibouWebGpu")]
    private static partial void JsConfigureSurface(string canvasId, int width, int height);

    [JSImport("createBuffer", "aibouWebGpu")]
    private static partial void JsCreateBuffer(int handle, int sizeBytes, int usage);

    [JSImport("destroyBuffer", "aibouWebGpu")]
    private static partial void JsDestroyBuffer(int handle);

    [JSImport("writeBuffer", "aibouWebGpu")]
    private static partial void JsWriteBuffer(int handle, [JSMarshalAs<JSType.MemoryView>] Span<byte> data, int dstOffset);

    [JSImport("createTexture", "aibouWebGpu")]
    private static partial void JsCreateTexture(int handle, int width, int height, int format, int usage);

    [JSImport("destroyTexture", "aibouWebGpu")]
    private static partial void JsDestroyTexture(int handle);

    [JSImport("writeTexture2D", "aibouWebGpu")]
    private static partial void JsWriteTexture2D(int handle, [JSMarshalAs<JSType.MemoryView>] Span<byte> rgbaPixels, int width, int height);

    [JSImport("createGraphicsPipeline", "aibouWebGpu")]
    private static partial void JsCreateGraphicsPipeline(
        int handle,
        string wgslCode,
        string vsEntry,
        string fsEntry,
        int vertexLayout,
        int colorFormat0,
        int colorFormat1,
        int colorFormat2,
        int colorFormat3,
        int depthFormat,
        int cullMode,
        int blendMode,
        int depthMode,
        int stencilFlags,
        int stencilMasks,
        int colorWriteEnabled,
        int bindingModel);

    [JSImport("createComputePipeline", "aibouWebGpu")]
    private static partial void JsCreateComputePipeline(int handle, string wgslCode, string entryPoint);

    [JSImport("destroyPipeline", "aibouWebGpu")]
    private static partial void JsDestroyPipeline(int handle);

    [JSImport("beginFrame", "aibouWebGpu")]
    private static partial void JsBeginFrame();

    [JSImport("submitCommandStream", "aibouWebGpu")]
    private static partial void JsSubmitCommandStream([JSMarshalAs<JSType.MemoryView>] Span<byte> commandStream);

    [JSImport("submitAndPresent", "aibouWebGpu")]
    private static partial void JsSubmitAndPresent();
}
