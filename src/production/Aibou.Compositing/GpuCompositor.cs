using Aibou.Drawing;
using Aibou.Drawing.Gpu;
using Aibou.Rhi;
using Aibou.Surfaces;

namespace Aibou.Compositing;

/// <summary>Renders linear premultiplied layers to an existing GPU drawing target.</summary>
public static class GpuCompositor
{
    /// <summary>Composites into the RGBA8 premultiplied GPU texture of an existing GPU surface.</summary>
    public static void Compose(
        GpuDrawingDevice device,
        IGpuSurface surface,
        ReadOnlySpan<CompositingLayer> layers)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(surface);
        if (!surface.HasGpuTexture)
        {
            throw new ArgumentException("The surface does not expose a usable GPU texture.", nameof(surface));
        }

        using GpuDrawingTarget target = device.WrapTexture(
            new RhiTextureHandle(surface.GpuTextureId),
            surface.Width,
            surface.Height,
            DrawingPixelFormat.Rgba8Unorm,
            DrawingAlphaMode.Premultiplied);
        Compose(device, target, layers);
    }

    /// <summary>
    /// Uploads filtered linear source layers and composites their transforms and premultiplied alpha on the
    /// GPU drawing device. Temporary source textures are released after submission; the RHI owns fence-safe
    /// native retirement. Output uses the target's RGBA8 precision.
    /// </summary>
    public static void Compose(
        GpuDrawingDevice device,
        GpuDrawingTarget target,
        ReadOnlySpan<CompositingLayer> layers)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(target);
        if (target.Width <= 0 || target.Height <= 0)
        {
            throw new ArgumentException("Target dimensions must be positive.", nameof(target));
        }

        if (target.PixelFormat != DrawingPixelFormat.Rgba8Unorm
            || target.AlphaMode != DrawingAlphaMode.Premultiplied)
        {
            throw new ArgumentException("GPU compositing requires a linear RGBA8 premultiplied target.", nameof(target));
        }

        for (int i = 0; i < layers.Length; i++)
        {
            if (!layers[i].TryGetInverse(out _))
            {
                throw new ArgumentException($"Layer {i} has a singular transform.", nameof(layers));
            }
        }

        IDrawingImage?[] uploads = new IDrawingImage?[layers.Length];
        try
        {
            for (int i = 0; i < layers.Length; i++)
            {
                CompositingLayer layer = layers[i];
                byte[] pixels = new byte[checked(layer.Width * layer.Height * 4)];
                for (int y = 0; y < layer.Height; y++)
                {
                    for (int x = 0; x < layer.Width; x++)
                    {
                        LinearRgba value = LinearCompositor.ApplyLayerFilters(layer, x, y);
                        int offset = (y * layer.Width + x) * 4;
                        float alpha = Math.Clamp(value.A, 0, 1);
                        pixels[offset + 3] = ToByte(alpha);
                        pixels[offset] = ToByte(Math.Clamp(value.R, 0, alpha));
                        pixels[offset + 1] = ToByte(Math.Clamp(value.G, 0, alpha));
                        pixels[offset + 2] = ToByte(Math.Clamp(value.B, 0, alpha));
                    }
                }

                uploads[i] = device.CreateImage(
                    layer.Width,
                    layer.Height,
                    DrawingPixelFormat.Rgba8Unorm,
                    DrawingAlphaMode.Premultiplied,
                    pixels);
            }

            using GpuDrawingCanvas canvas = device.BeginDraw(target);
            canvas.Clear(DrawingColor.Transparent);
            canvas.SamplingMode = DrawingSamplingMode.Linear;
            for (int i = 0; i < layers.Length; i++)
            {
                CompositingLayer layer = layers[i];
                IDrawingImage upload = uploads[i]
                    ?? throw new InvalidOperationException("GPU source upload was not created.");
                canvas.SetTransform(layer.Transform);
                canvas.DrawImage(
                    upload,
                    new DrawingRect(0, 0, layer.Width, layer.Height),
                    new DrawingRect(0, 0, layer.Width, layer.Height));
            }
        }
        finally
        {
            foreach (IDrawingImage? upload in uploads)
            {
                upload?.Dispose();
            }
        }
    }

    private static byte ToByte(float value) =>
        (byte)Math.Clamp((int)MathF.Round(Math.Clamp(value, 0, 1) * 255), 0, 255);
}
