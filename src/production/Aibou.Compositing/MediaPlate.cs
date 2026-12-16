using System.Buffers.Binary;
using Aibou.Drawing;
using Aibou.Drawing.Gpu;
using Aibou.Media;
using Aibou.Surfaces;

namespace Aibou.Compositing;

/// <summary>Publishes decoded video to independently addressable drawing surfaces on the frame owner.</summary>
public static class MediaPlate
{
    /// <summary>
    /// Converts tightly packed straight sRGB RGBA8 to linear premultiplied RGBA8.
    /// All inputs are borrowed for this call. An optional matching GPU image receives one full upload.
    /// Reuse the surface and texture across frames; retire the image through its owning device.
    /// </summary>
    public static void PresentSrgb(MediaBuffer frame, PixelSurface surface, GpuDrawingImage? texture = null)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(surface);
        MediaFormat format = frame.Format;
        if ((format.TransferFunction is not null &&
            !string.Equals(format.TransferFunction, "srgb", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(format.TransferFunction, "iec61966-2-1", StringComparison.OrdinalIgnoreCase)) ||
            (format.AlphaMode is not null && !string.Equals(format.AlphaMode, "straight", StringComparison.OrdinalIgnoreCase)) ||
            (format.ColorRange is not null && !string.Equals(format.ColorRange, "full", StringComparison.OrdinalIgnoreCase)))
        {
            throw new NotSupportedException("Convert to full-range straight sRGB before publishing this plate.");
        }

        if (format.Kind != MediaStreamKind.Video ||
            !string.Equals(format.PixelFormat, "rgba", StringComparison.OrdinalIgnoreCase) ||
            format.Width != surface.Width || format.Height != surface.Height ||
            frame.Length != checked(surface.Width * surface.Height * 4) ||
            surface.AlphaMode != SurfaceAlphaMode.Premultiplied)
        {
            throw new ArgumentException("Expected matching straight RGBA8 video and premultiplied surface.", nameof(frame));
        }

        if (texture is not null && (texture.Width != surface.Width || texture.Height != surface.Height ||
            texture.PixelFormat != DrawingPixelFormat.Rgba8Unorm || texture.AlphaMode != DrawingAlphaMode.Premultiplied))
        {
            throw new ArgumentException("Expected a matching premultiplied RGBA8 texture.", nameof(texture));
        }

        ReadOnlySpan<byte> source = frame.Data.Span;
        Span<byte> output = surface.WriteRgba8Pixels();
        for (int i = 0; i < source.Length; i += 4)
        {
            var color = DrawingColor.FromRgba8Straight(BinaryPrimitives.ReadUInt32BigEndian(source[i..]));
            BinaryPrimitives.WriteUInt32BigEndian(output[i..], color.SrgbToLinear().ToRgba8Premultiplied());
        }

        surface.MarkDirty();
        texture?.UploadRegion(output, 0, 0, surface.Width, surface.Height);
    }
}
