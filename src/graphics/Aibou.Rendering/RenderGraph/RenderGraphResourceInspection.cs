using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using Aibou.Rhi;

namespace Aibou.Rendering.RenderGraph;

/// <summary>A detached GPU-content snapshot for one render-graph texture or readback buffer range.</summary>
public sealed class RenderGraphResourceInspection
{
    /// <summary>The maximum byte count accepted for one inspection.</summary>
    public const int MaximumDataBytes = 16 * 1024 * 1024;

    private const int MaxHexPreviewBytes = 4096;
    private readonly byte[] _data;
    private readonly Half[] _halfData;

    internal RenderGraphResourceInspection(
        RenderGraphInspectionStatus status,
        string resourceName,
        string? detail,
        ulong frameIndex,
        uint width,
        uint height,
        RhiFormat format,
        ulong bufferOffset,
        byte[]? data,
        Half[]? halfData = null)
    {
        Status = status;
        ResourceName = resourceName;
        Detail = detail ?? string.Empty;
        FrameIndex = frameIndex;
        Width = width;
        Height = height;
        Format = format;
        BufferOffset = bufferOffset;
        _data = data ?? [];
        _halfData = halfData ?? [];
        Data = _data;
        HalfData = _halfData;
    }

    /// <summary>Gets whether the requested bytes were read successfully.</summary>
    public bool Succeeded => Status == RenderGraphInspectionStatus.Success;
    /// <summary>Gets the inspection result.</summary>
    public RenderGraphInspectionStatus Status { get; }
    /// <summary>Gets the graph resource name or caller-provided buffer label.</summary>
    public string ResourceName { get; }
    /// <summary>Gets an explanatory message when inspection did not succeed.</summary>
    public string Detail { get; }
    /// <summary>Gets the frame associated with the snapshot.</summary>
    public ulong FrameIndex { get; }
    /// <summary>Gets the texture width, or zero for buffers and unsuccessful inspections.</summary>
    public uint Width { get; }
    /// <summary>Gets the texture height, or zero for buffers and unsuccessful inspections.</summary>
    public uint Height { get; }
    /// <summary>Gets the texture format, or the default format for buffers.</summary>
    public RhiFormat Format { get; }
    /// <summary>Gets the source byte offset for buffer-range snapshots, or zero for textures.</summary>
    public ulong BufferOffset { get; }
    /// <summary>Gets tightly packed RGBA8 texture pixels or the requested buffer bytes; empty for RGBA16F textures.</summary>
    public ReadOnlyMemory<byte> Data { get; }
    /// <summary>Gets exact row-major RGBA half-float texture channels; empty unless the inspected texture is RGBA16F.</summary>
    public ReadOnlyMemory<Half> HalfData { get; }

    /// <summary>Gets an individual RGBA8 texture pixel.</summary>
    /// <exception cref="InvalidOperationException">The snapshot is not a successful RGBA8 texture.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The pixel coordinates are outside the texture.</exception>
    public RenderGraphRgba8Pixel GetTexturePixel(uint x, uint y)
    {
        if (!Succeeded || Width == 0 || Height == 0 || Data.Length != checked((int)((ulong)Width * Height * 4)))
        {
            throw new InvalidOperationException("This inspection does not contain a successful RGBA8 texture snapshot.");
        }
        if (x >= Width)
        {
            throw new ArgumentOutOfRangeException(nameof(x), "The pixel coordinate is outside the texture.");
        }
        if (y >= Height)
        {
            throw new ArgumentOutOfRangeException(nameof(y), "The pixel coordinate is outside the texture.");
        }

        int offset = checked((int)(((ulong)y * Width + x) * 4));
        return new RenderGraphRgba8Pixel(_data[offset], _data[offset + 1], _data[offset + 2], _data[offset + 3]);
    }

    /// <summary>Gets an individual RGBA16F texture pixel without clamping or conversion.</summary>
    /// <exception cref="InvalidOperationException">The snapshot is not a successful RGBA16F texture.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The pixel coordinates are outside the texture.</exception>
    public RenderGraphRgba16FloatPixel GetTexturePixelRgba16Float(uint x, uint y)
    {
        if (!Succeeded || Format != RhiFormat.R16G16B16A16_Float ||
            (ulong)HalfData.Length != (ulong)Width * Height * 4)
        {
            throw new InvalidOperationException("This inspection does not contain a successful RGBA16F texture snapshot.");
        }
        if (x >= Width)
        {
            throw new ArgumentOutOfRangeException(nameof(x), "The pixel coordinate is outside the texture.");
        }
        if (y >= Height)
        {
            throw new ArgumentOutOfRangeException(nameof(y), "The pixel coordinate is outside the texture.");
        }

        int offset = checked((int)(((ulong)y * Width + x) * 4));
        return new RenderGraphRgba16FloatPixel(
            _halfData[offset],
            _halfData[offset + 1],
            _halfData[offset + 2],
            _halfData[offset + 3]);
    }

    /// <summary>Reads a byte range from a backend readback buffer when supported.</summary>
    /// <remarks>This does not wait for submitted work. The caller must ensure the buffer is complete and remains valid.</remarks>
    /// <param name="device">The device owning the buffer.</param>
    /// <param name="buffer">A backend-supported readback buffer handle.</param>
    /// <param name="sourceOffsetBytes">Offset into the buffer.</param>
    /// <param name="lengthBytes">Number of bytes to copy, bounded by <see cref="MaximumDataBytes"/>.</param>
    /// <param name="resourceName">A label for the returned snapshot.</param>
    /// <returns>A detached range snapshot or a failure result if the backend does not support the range.</returns>
    public static RenderGraphResourceInspection CaptureBufferRange(
        IRhiDevice device,
        RhiBufferHandle buffer,
        ulong sourceOffsetBytes,
        int lengthBytes,
        string resourceName = "Buffer")
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceName);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lengthBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(lengthBytes, MaximumDataBytes);
        if (!buffer.IsValid)
        {
            return new RenderGraphResourceInspection(
                RenderGraphInspectionStatus.ReadbackUnavailable,
                resourceName,
                "The buffer handle is invalid.",
                device.CurrentFrameIndex,
                0,
                0,
                default,
                sourceOffsetBytes,
                null);
        }
        byte[] data = new byte[lengthBytes];
        bool copied = device.TryCopyReadbackBuffer(buffer, data, sourceOffsetBytes);
        return new RenderGraphResourceInspection(
            copied ? RenderGraphInspectionStatus.Success : RenderGraphInspectionStatus.ReadbackUnavailable,
            resourceName,
            copied ? null : $"Backend '{device.BackendName}' could not copy this buffer range.",
            device.CurrentFrameIndex,
            0,
            0,
            default,
            sourceOffsetBytes,
            copied ? data : null);
    }

    /// <summary>Creates a standalone HTML preview or hex dump for this snapshot.</summary>
    public string ToHtml()
    {
        var html = new StringBuilder(Succeeded ? Math.Min(_data.Length * 2, MaximumDataBytes * 2) + 1024 : 1024);
        html.Append("<!doctype html><html lang=\"en\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">")
            .Append("<title>Render-graph resource inspection</title><style>")
            .Append("body{font:16px/1.5 system-ui,sans-serif;margin:2rem;max-width:1000px}canvas{max-width:100%;height:auto;image-rendering:pixelated;outline:1px solid #888}")
            .Append("pre{white-space:pre-wrap;overflow-wrap:anywhere}output{display:block;margin:.5rem 0}")
            .Append("</style><main><h1>Render-graph resource inspection</h1><p><strong>")
            .Append(WebUtility.HtmlEncode(ResourceName)).Append("</strong> · frame ")
            .Append(FrameIndex.ToString(CultureInfo.InvariantCulture)).Append("</p>");

        if (!Succeeded)
        {
            html.Append("<p>").Append(WebUtility.HtmlEncode(Status.ToString())).Append(": ")
                .Append(WebUtility.HtmlEncode(Detail)).Append("</p>");
        }
        else if (Width != 0 && Height != 0)
        {
            bool isRgba16Float = Format == RhiFormat.R16G16B16A16_Float &&
                (ulong)_halfData.Length == (ulong)Width * Height * 4;
            byte[] previewPixels = isRgba16Float ? CreateRgba16FloatPreview() : _data;
            html.Append("<p>").Append(Width.ToString(CultureInfo.InvariantCulture)).Append(" × ")
                .Append(Height.ToString(CultureInfo.InvariantCulture)).Append(" · ")
                .Append(WebUtility.HtmlEncode(Format.ToString())).Append("</p><canvas id=\"preview\" width=\"")
                .Append(Width.ToString(CultureInfo.InvariantCulture)).Append("\" height=\"")
                .Append(Height.ToString(CultureInfo.InvariantCulture)).Append("\" aria-label=\"")
                .Append(WebUtility.HtmlEncode(ResourceName)).Append(" texture preview\"></canvas>")
                .Append("<output id=\"pixel\" aria-live=\"polite\">Click a pixel to inspect its RGBA values.</output><script>")
                .Append("const b=atob('").Append(Convert.ToBase64String(previewPixels)).Append("');const p=new Uint8ClampedArray(b.length);for(let i=0;i<b.length;i++)p[i]=b.charCodeAt(i);")
                .Append("const c=document.getElementById('preview'),x=c.getContext('2d');x.putImageData(new ImageData(p,c.width,c.height),0,0);");
            if (isRgba16Float)
            {
                html.Append("const hb=atob('").Append(Convert.ToBase64String(MemoryMarshal.AsBytes(_halfData.AsSpan()))).Append("');");
            }
            html
                .Append("c.addEventListener('click',e=>{const r=c.getBoundingClientRect(),a=Math.min(c.width-1,Math.floor((e.clientX-r.left)*c.width/r.width)),d=Math.min(c.height-1,Math.floor((e.clientY-r.top)*c.height/r.height)),i=(d*c.width+a)*4;")
                .Append(isRgba16Float
                    ? "function h(j){const n=hb.charCodeAt(j*2)|(hb.charCodeAt(j*2+1)<<8),s=(n&32768)?-1:1,e=(n>>10)&31,f=n&1023;return e===0?s*Math.pow(2,-14)*(f/1024):e===31?(f?NaN:s*Infinity):s*Math.pow(2,e-15)*(1+f/1024)}"
                        + "const v=[h(i),h(i+1),h(i+2),h(i+3)].map(q=>Number.isFinite(q)?q.toPrecision(7):String(q));"
                        + "document.getElementById('pixel').textContent=`(${a}, ${d}) RGBA16F: ${v.join(', ')}`});"
                    : "document.getElementById('pixel').textContent=`(${a}, ${d}) RGBA: ${p[i]}, ${p[i+1]}, ${p[i+2]}, ${p[i+3]}`});")
                .Append("</script>")
                .Append(isRgba16Float ? "<p class=\"muted\">Preview uses Reinhard tone mapping; clicked values are original RGBA16F channels.</p>" : string.Empty);
        }
        else
        {
            html.Append("<p>").Append(_data.Length.ToString(CultureInfo.InvariantCulture))
                .Append(" bytes from offset ").Append(BufferOffset.ToString(CultureInfo.InvariantCulture))
                .Append(".</p><pre>");
            int displayLength = Math.Min(_data.Length, MaxHexPreviewBytes);
            for (int i = 0; i < displayLength; i++)
            {
                if (i != 0)
                {
                    html.Append(i % 16 == 0 ? "\n" : " ");
                }
                html.Append(_data[i].ToString("x2", CultureInfo.InvariantCulture));
            }
            if (displayLength < _data.Length)
            {
                html.Append("\n… (hex view limited to the first ")
                    .Append(MaxHexPreviewBytes.ToString(CultureInfo.InvariantCulture))
                    .Append(" bytes)");
            }
            html.Append("</pre>");
        }

        return html.Append("</main></html>").ToString();
    }

    /// <summary>Writes the standalone preview or hex report to <paramref name="path"/>.</summary>
    public void WriteHtml(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        File.WriteAllText(path, ToHtml(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    internal static RenderGraphResourceInspection Failure(
        RenderGraphInspectionStatus status,
        string resourceName,
        string detail,
        ulong frameIndex,
        uint width = 0,
        uint height = 0,
        RhiFormat format = default) =>
        new(status, resourceName, detail, frameIndex, width, height, format, 0, null);

    internal static RenderGraphResourceInspection Texture(
        string name,
        ulong frameIndex,
        uint width,
        uint height,
        RhiFormat format,
        byte[] data) =>
        new(RenderGraphInspectionStatus.Success, name, null, frameIndex, width, height, format, 0, data);

    internal static RenderGraphResourceInspection Rgba16FloatTexture(
        string name,
        ulong frameIndex,
        uint width,
        uint height,
        Half[] data) =>
        new(RenderGraphInspectionStatus.Success, name, null, frameIndex, width, height,
            RhiFormat.R16G16B16A16_Float, 0, null, data);

    private byte[] CreateRgba16FloatPreview()
    {
        var pixels = new byte[_halfData.Length];
        for (int i = 0; i < _halfData.Length; i += 4)
        {
            pixels[i] = PreviewRgb((float)_halfData[i]);
            pixels[i + 1] = PreviewRgb((float)_halfData[i + 1]);
            pixels[i + 2] = PreviewRgb((float)_halfData[i + 2]);
            float alpha = (float)_halfData[i + 3];
            pixels[i + 3] = float.IsFinite(alpha)
                ? (byte)MathF.Round(Math.Clamp(alpha, 0f, 1f) * byte.MaxValue)
                : (byte)0;
        }

        return pixels;
    }

    private static byte PreviewRgb(float value)
    {
        if (!float.IsFinite(value) || value <= 0f)
        {
            return 0;
        }

        float mapped = value / (1f + value);
        float encoded = mapped <= 0.0031308f
            ? mapped * 12.92f
            : 1.055f * MathF.Pow(mapped, 1f / 2.4f) - 0.055f;
        return (byte)MathF.Round(Math.Clamp(encoded, 0f, 1f) * byte.MaxValue);
    }
}
