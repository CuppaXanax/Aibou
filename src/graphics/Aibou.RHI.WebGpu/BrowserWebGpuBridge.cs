using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text;

namespace Aibou.RHI.WebGpu;

/// <summary>
/// Connects <see cref="WebGpuRHIDevice"/> directly to the browser's <c>navigator.gpu</c> WebGPU API via .NET WebAssembly JSInterop.
/// </summary>
[SupportedOSPlatform("browser")]
public sealed partial class BrowserWebGpuBridge : IWebGpuNativeBridge
{
    /// <summary>Gets the adapter name.</summary>
    public string AdapterName => JsGetAdapterName();
    /// <summary>Gets the is software adapter.</summary>
    public bool IsSoftwareAdapter => false;
    /// <inheritdoc />
    public bool SupportsTextureCompressionBc => JsGetSupportsTextureCompressionBc();

    /// <summary>Gets the preferred canvas format.</summary>
    public RHIFormat PreferredCanvasFormat =>
        JsGetPreferredCanvasFormat() == "rgba8unorm"
            ? RHIFormat.R8G8B8A8_UNorm
            : RHIFormat.B8G8R8A8_UNorm;

    /// <summary>Creates buffer.</summary>
    public void CreateBuffer(uint handle, in RHIBufferDesc desc) =>
        JsCreateBuffer((int)handle, (int)desc.SizeBytes, (int)desc.Usage);

    /// <summary>Destroys buffer.</summary>
    public void DestroyBuffer(uint handle) => JsDestroyBuffer((int)handle);

    /// <summary>Writes the supplied bytes to a browser buffer at the specified byte offset.</summary>
    public void WriteBuffer(uint handle, ReadOnlySpan<byte> data, ulong dstOffsetBytes)
    {
        if (data.IsEmpty)
        {
            return;
        }

        Span<byte> view = MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(data), data.Length);
        JsWriteBuffer((int)handle, view, (int)dstOffsetBytes);
    }

    /// <summary>Creates texture.</summary>
    public void CreateTexture(uint handle, in RHITextureDesc desc) =>
        JsCreateTexture((int)handle, (int)desc.Width, (int)desc.Height, (int)desc.Format, (int)desc.Usage, (int)desc.MipLevels);

    /// <summary>Destroys texture.</summary>
    public void DestroyTexture(uint handle) => JsDestroyTexture((int)handle);

    /// <summary>Uploads RGBA pixel data to mip level 0 of a two-dimensional texture.</summary>
    public void WriteTexture2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height)
        => WriteTextureMip(handle, rgbaPixels, width, height, 0);

    /// <summary>Uploads a sub-rectangle of pixel data into mip level 0 of a two-dimensional texture.</summary>
    public void WriteTextureRegion2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0)
    {
        if (rgbaPixels.IsEmpty || width == 0 || height == 0)
        {
            return;
        }

        Span<byte> view = MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(rgbaPixels), rgbaPixels.Length);
        JsWriteTextureRegion2D((int)handle, view, (int)x, (int)y, (int)width, (int)height, (int)sourceRowStrideBytes);
    }

    /// <summary>Uploads RGBA pixel data to the specified texture mip level.</summary>
    public void WriteTextureMip(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel)
    {
        if (rgbaPixels.IsEmpty)
        {
            return;
        }

        Span<byte> view = MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(rgbaPixels), rgbaPixels.Length);
        JsWriteTextureMip((int)handle, view, (int)width, (int)height, (int)mipLevel);
    }

    /// <summary>Reads back one packed RGBA8 texel after submitted WebGPU work has completed.</summary>
    public static async Task<uint> ReadTexturePixelAsync(uint handle, uint x, uint y) =>
        uint.Parse(await JsReadTexturePixelAsync((int)handle, (int)x, (int)y), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Creates graphics pipeline.</summary>
    public void CreateGraphicsPipeline(uint handle, RHIGraphicsPipelineDesc desc)
    {
        WebGpuRHIDevice.ValidateColorAttachments(desc);
        string vertexWgsl = desc.VertexShaderBytecode.Length > 0
            ? Encoding.UTF8.GetString(desc.VertexShaderBytecode.Span)
            : string.Empty;
        string pixelWgsl = desc.PixelShaderBytecode.Length > 0
            ? Encoding.UTF8.GetString(desc.PixelShaderBytecode.Span)
            : string.Empty;
        int colorFormat0 = desc.ColorTargetFormats.Length > 0 ? (int)desc.ColorTargetFormats[0] : (int)RHIFormat.Unknown;
        int colorFormat1 = desc.ColorTargetFormats.Length > 1 ? (int)desc.ColorTargetFormats[1] : (int)RHIFormat.Unknown;
        int colorFormat2 = desc.ColorTargetFormats.Length > 2 ? (int)desc.ColorTargetFormats[2] : (int)RHIFormat.Unknown;
        int colorFormat3 = desc.ColorTargetFormats.Length > 3 ? (int)desc.ColorTargetFormats[3] : (int)RHIFormat.Unknown;
        int stencilFlags = desc.Stencil.Enabled
            ? (1
                | (((int)desc.Stencil.Compare & 0xF) << 1)
                | (((int)desc.Stencil.PassOp & 0xF) << 5)
                | (((int)desc.Stencil.FailOp & 0xF) << 9)
                | (((int)desc.Stencil.DepthFailOp & 0xF) << 13))
            : 0;
        int stencilMasks = (desc.Stencil.ReadMask & 0xFF) | ((desc.Stencil.WriteMask & 0xFF) << 8);

        int elemCount = desc.VertexLayout.Length;
        Span<byte> vertexElements = elemCount > 0 ? new byte[elemCount * 8] : Span<byte>.Empty;
        uint computedStride = 0;
        for (int i = 0; i < elemCount; i++)
        {
            RHIVertexElement el = desc.VertexLayout[i];
            ushort location = el.Location >= 0 ? (ushort)el.Location : (ushort)i;
            int off = i * 8;
            BinaryPrimitives.WriteUInt16LittleEndian(vertexElements.Slice(off, 2), location);
            vertexElements[off + 2] = (byte)el.Format;
            vertexElements[off + 3] = 0;
            BinaryPrimitives.WriteUInt32LittleEndian(vertexElements.Slice(off + 4, 4), el.OffsetBytes);

            uint end = el.OffsetBytes + GetVertexFormatSize(el.Format);
            if (end > computedStride)
            {
                computedStride = end;
            }
        }
        uint strideBytes = desc.VertexStrideBytes > 0 ? desc.VertexStrideBytes : computedStride;

        int targetCount = desc.ColorTargetFormats.Length;
        Span<byte> targetBlends = targetCount > 0 ? new byte[targetCount * 8] : Span<byte>.Empty;
        for (int i = 0; i < targetCount; i++)
        {
            RHIBlendDesc blend;
            if (desc.TargetBlends is { Length: > 0 } tb)
            {
                blend = i < tb.Length ? tb[i] : tb[^1];
            }
            else if (desc.BlendState.HasValue)
            {
                blend = desc.BlendState.Value;
            }
            else
            {
                blend = RHIBlendDesc.FromMode(desc.BlendMode, desc.ColorWriteEnabled);
            }

            int off = i * 8;
            targetBlends[off + 0] = blend.Enabled ? (byte)1 : (byte)0;
            targetBlends[off + 1] = (byte)blend.SrcColor;
            targetBlends[off + 2] = (byte)blend.DstColor;
            targetBlends[off + 3] = (byte)blend.ColorOp;
            targetBlends[off + 4] = (byte)blend.SrcAlpha;
            targetBlends[off + 5] = (byte)blend.DstAlpha;
            targetBlends[off + 6] = (byte)blend.AlphaOp;
            targetBlends[off + 7] = (byte)blend.WriteMask;
        }

        Span<byte> bindingBytes = SerializeBindings(desc.ShaderLayout, desc.Bindings);

        JsCreateGraphicsPipeline(
            (int)handle,
            vertexWgsl,
            pixelWgsl,
            desc.VertexEntryPoint,
            desc.PixelEntryPoint,
            vertexElements,
            (int)strideBytes,
            colorFormat0,
            colorFormat1,
            colorFormat2,
            colorFormat3,
            (int)desc.DepthTargetFormat,
            (int)desc.CullMode,
            targetBlends,
            (int)desc.DepthMode,
            stencilFlags,
            stencilMasks,
            (int)desc.BindingModel,
            bindingBytes,
            (int)desc.Topology,
            desc.ShaderLayout is not null);
    }

    /// <summary>Creates compute pipeline.</summary>
    public void CreateComputePipeline(uint handle, RHIComputePipelineDesc desc)
    {
        string wgsl = desc.ComputeShaderBytecode.Length > 0
            ? Encoding.UTF8.GetString(desc.ComputeShaderBytecode.Span)
            : string.Empty;
        Span<byte> bindingBytes = SerializeBindings(desc.ShaderLayout, desc.Bindings);
        JsCreateComputePipeline((int)handle, wgsl, desc.EntryPoint, bindingBytes, desc.ShaderLayout is not null);
    }

    private static uint GetVertexFormatSize(RHIVertexFormat format) => format switch
    {
        RHIVertexFormat.Float2 => 8,
        RHIVertexFormat.Float3 => 12,
        RHIVertexFormat.Float4 => 16,
        RHIVertexFormat.UInt4 => 16,
        RHIVertexFormat.UNorm8x4 => 4,
        RHIVertexFormat.UNorm16x2 => 4,
        _ => 12
    };

    private static Span<byte> SerializeBindings(RHIShaderLayout? layout, RHIBindGroupLayoutEntry[]? fallback)
    {
        if (layout is not null)
        {
            IReadOnlyList<RHIShaderBinding> shaderBindings = layout.Bindings;
            if (shaderBindings.Count == 0)
            {
                return Span<byte>.Empty;
            }

            byte[] data = new byte[shaderBindings.Count * 16];
            for (int i = 0; i < shaderBindings.Count; i++)
            {
                RHIShaderBinding binding = shaderBindings[i];
                if (binding.Group > byte.MaxValue || binding.Binding > byte.MaxValue)
                {
                    throw new NotSupportedException($"WebGPU manifest addresses are limited to 8-bit group and binding indices; got {binding.Group}:{binding.Binding}.");
                }
                if (binding.Kind == RHIBindingKind.StorageTexture2D && binding.StorageFormat == RHIFormat.Unknown)
                {
                    throw new ArgumentException($"Storage texture {binding.Group}:{binding.Binding} requires a declared WebGPU storage format.", nameof(layout));
                }
                int off = i * 16;
                data[off] = checked((byte)binding.Group);
                data[off + 1] = checked((byte)binding.Binding);
                data[off + 2] = (byte)binding.Kind;
                data[off + 3] = (byte)binding.SampleType;
                data[off + 4] = (byte)binding.Visibility;
                data[off + 5] = binding.HasDynamicOffset ? (byte)1 : (byte)0;
                data[off + 6] = (byte)binding.SamplerType;
                BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(off + 7, 4), binding.ByteSize);
                BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(off + 11, 4), (uint)binding.StorageFormat);
                data[off + 15] = binding.StorageReadWrite ? (byte)1 : (byte)0;
            }

            return data;
        }

        if (fallback is null || fallback.Length == 0)
        {
            return Span<byte>.Empty;
        }

        byte[] legacyData = new byte[fallback.Length * 16];
        for (int i = 0; i < fallback.Length; i++)
        {
            RHIBindGroupLayoutEntry b = fallback[i];
            if (b.Group > byte.MaxValue || b.Binding > byte.MaxValue)
            {
                throw new NotSupportedException($"WebGPU manifest addresses are limited to 8-bit group and binding indices; got {b.Group}:{b.Binding}.");
            }
            int off = i * 16;
            legacyData[off + 0] = (byte)b.Group;
            legacyData[off + 1] = (byte)b.Binding;
            legacyData[off + 2] = (byte)b.Kind;
            legacyData[off + 3] = (byte)b.SampleType;
            legacyData[off + 4] = (byte)b.Visibility;
            legacyData[off + 5] = b.HasDynamicOffset ? (byte)1 : (byte)0;
            legacyData[off + 6] = (byte)b.SamplerType;
            BinaryPrimitives.WriteUInt32LittleEndian(legacyData.AsSpan(off + 7, 4), 0);
            BinaryPrimitives.WriteUInt32LittleEndian(legacyData.AsSpan(off + 11, 4),
                b.Kind == RHIBindingKind.StorageTexture2D ? (uint)RHIFormat.R8G8B8A8_UNorm : 0);
            legacyData[off + 15] = 0;
        }

        return legacyData;
    }

    /// <summary>Destroys pipeline.</summary>
    public void DestroyPipeline(uint handle) => JsDestroyPipeline((int)handle);

    /// <summary>Configures the rendering surface for the requested window and dimensions.</summary>
    public void ConfigureSurface(string canvasId, uint width, uint height) =>
        JsConfigureSurface(canvasId, (int)width, (int)height);

    /// <summary>Notifies the browser host that the device is beginning a frame.</summary>
    public void BeginFrame() => JsBeginFrame();

    /// <summary>Forwards encoded command bytes to the browser host for WebGPU processing.</summary>
    public void SubmitCommandStream(ReadOnlySpan<byte> commandStream)
    {
        if (commandStream.IsEmpty)
        {
            return;
        }

        Span<byte> view = MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(commandStream), commandStream.Length);
        JsSubmitCommandStream(view);
    }

    /// <summary>Asks the browser host to complete submission and present the current canvas frame.</summary>
    public void SubmitAndPresent() => JsSubmitAndPresent();

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose() { }

    [JSImport("getAdapterName", "aibouWebGpu")]
    private static partial string JsGetAdapterName();

    [JSImport("getPreferredCanvasFormat", "aibouWebGpu")]
    private static partial string JsGetPreferredCanvasFormat();

    [JSImport("getSupportsTextureCompressionBc", "aibouWebGpu")]
    private static partial bool JsGetSupportsTextureCompressionBc();

    [JSImport("configureSurface", "aibouWebGpu")]
    private static partial void JsConfigureSurface(string canvasId, int width, int height);

    [JSImport("createBuffer", "aibouWebGpu")]
    private static partial void JsCreateBuffer(int handle, int sizeBytes, int usage);

    [JSImport("destroyBuffer", "aibouWebGpu")]
    private static partial void JsDestroyBuffer(int handle);

    [JSImport("writeBuffer", "aibouWebGpu")]
    private static partial void JsWriteBuffer(int handle, [JSMarshalAs<JSType.MemoryView>] Span<byte> data, int dstOffset);

    [JSImport("createTexture", "aibouWebGpu")]
    private static partial void JsCreateTexture(int handle, int width, int height, int format, int usage, int mipLevels);

    [JSImport("destroyTexture", "aibouWebGpu")]
    private static partial void JsDestroyTexture(int handle);

    [JSImport("readTexturePixel", "aibouWebGpu")]
    private static partial Task<string> JsReadTexturePixelAsync(int handle, int x, int y);

    [JSImport("writeTexture2D", "aibouWebGpu")]
    private static partial void JsWriteTexture2D(int handle, [JSMarshalAs<JSType.MemoryView>] Span<byte> rgbaPixels, int width, int height);

    [JSImport("writeTextureRegion2D", "aibouWebGpu")]
    private static partial void JsWriteTextureRegion2D(int handle, [JSMarshalAs<JSType.MemoryView>] Span<byte> rgbaPixels, int x, int y, int width, int height, int sourceRowStrideBytes);

    [JSImport("writeTextureMip", "aibouWebGpu")]
    private static partial void JsWriteTextureMip(int handle, [JSMarshalAs<JSType.MemoryView>] Span<byte> rgbaPixels, int width, int height, int mipLevel);

    [JSImport("createGraphicsPipeline", "aibouWebGpu")]
    private static partial void JsCreateGraphicsPipeline(
        int handle,
        string vertexWgsl,
        string pixelWgsl,
        string vsEntry,
        string fsEntry,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> vertexElements,
        int vertexStrideBytes,
        int colorFormat0,
        int colorFormat1,
        int colorFormat2,
        int colorFormat3,
        int depthFormat,
        int cullMode,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> targetBlends,
        int depthMode,
        int stencilFlags,
        int stencilMasks,
        int bindingModel,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> bindingEntries,
        int topology,
        bool hasShaderLayout);

    [JSImport("createComputePipeline", "aibouWebGpu")]
    private static partial void JsCreateComputePipeline(
        int handle,
        string wgslCode,
        string entryPoint,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> bindingEntries,
        bool hasShaderLayout);

    [JSImport("destroyPipeline", "aibouWebGpu")]
    private static partial void JsDestroyPipeline(int handle);

    [JSImport("beginFrame", "aibouWebGpu")]
    private static partial void JsBeginFrame();

    [JSImport("submitCommandStream", "aibouWebGpu")]
    private static partial void JsSubmitCommandStream([JSMarshalAs<JSType.MemoryView>] Span<byte> commandStream);

    [JSImport("submitAndPresent", "aibouWebGpu")]
    private static partial void JsSubmitAndPresent();
}
