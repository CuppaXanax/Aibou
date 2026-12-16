using Aibou.Drawing;
using Aibou.Drawing.Gpu;
using Aibou.Rhi;
using Aibou.Surfaces;

namespace Aibou.Compositing;

/// <summary>Prepares reusable uploaded layers and composites them through the GPU drawing device.</summary>
public static class GpuCompositor
{
    /// <summary>Filters and uploads one layer for repeated GPU composition.</summary>
    public static PreparedGpuLayer PrepareLayer(GpuDrawingDevice device, in CompositingLayer layer)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (!layer.TryGetInverse(out _))
        {
            throw new ArgumentException("Layer transform must be invertible.", nameof(layer));
        }

        byte[] pixels = PackPixels(layer);
        IDrawingImage image = device.CreateImage(
            layer.Width,
            layer.Height,
            DrawingPixelFormat.Rgba8Unorm,
            DrawingAlphaMode.Premultiplied,
            pixels);
        if (image is not GpuDrawingImage gpuImage)
        {
            image.Dispose();
            throw new InvalidOperationException("GPU drawing device returned a non-GPU image.");
        }

        return new PreparedGpuLayer(device, gpuImage, layer.Width, layer.Height, layer.Transform, layer.BlendMode);
    }

    /// <summary>Composites reusable uploaded layers without per-frame source image allocations or uploads.</summary>
    public static void Compose(
        GpuDrawingDevice device,
        GpuDrawingTarget target,
        ReadOnlySpan<PreparedGpuLayer> layers)
    {
        ValidateTarget(device, target);
        ValidateLayers(device, target, layers);

        int acquired = 0;
        try
        {
            for (; acquired < layers.Length; acquired++)
            {
                layers[acquired].AcquireUse();
            }

            using GpuDrawingCanvas canvas = device.BeginDraw(target);
            canvas.Clear(DrawingColor.Transparent);
            canvas.SamplingMode = DrawingSamplingMode.Linear;
            for (int i = 0; i < layers.Length; i++)
            {
                PreparedGpuLayer layer = layers[i];
                canvas.SetTransform(layer.Transform);
                canvas.BlendMode = layer.BlendMode switch
                {
                    CompositingBlendMode.SourceOver => DrawingBlendMode.SourceOver,
                    CompositingBlendMode.Additive => DrawingBlendMode.Additive,
                    _ => throw new NotSupportedException($"GPU compositing does not support {layer.BlendMode}.")
                };
                canvas.DrawImage(
                    layer.Image,
                    new DrawingRect(0, 0, layer.Width, layer.Height),
                    new DrawingRect(0, 0, layer.Width, layer.Height));
            }
        }
        finally
        {
            for (int i = acquired - 1; i >= 0; i--)
            {
                layers[i].ReleaseUse();
            }
        }
    }

    /// <summary>Composites into the RGBA8 premultiplied GPU texture of an existing GPU surface.</summary>
    public static void Compose(
        GpuDrawingDevice device,
        IGpuSurface surface,
        ReadOnlySpan<PreparedGpuLayer> layers)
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

    /// <summary>One-shot convenience overload; use <see cref="PrepareLayer"/> for reusable sources.</summary>
    public static void Compose(
        GpuDrawingDevice device,
        GpuDrawingTarget target,
        ReadOnlySpan<CompositingLayer> layers)
    {
        ArgumentNullException.ThrowIfNull(device);
        ValidateTarget(device, target);
        for (int i = 0; i < layers.Length; i++)
        {
            ValidateGpuBlendMode(layers[i].BlendMode, i);
        }

        PreparedGpuLayer[] prepared = new PreparedGpuLayer[layers.Length];
        int preparedCount = 0;
        try
        {
            for (; preparedCount < layers.Length; preparedCount++)
            {
                prepared[preparedCount] = PrepareLayer(device, layers[preparedCount]);
            }

            Compose(device, target, prepared);
        }
        finally
        {
            for (int i = preparedCount - 1; i >= 0; i--)
            {
                prepared[i].Dispose();
            }
        }
    }

    /// <summary>One-shot convenience overload that targets an existing GPU surface.</summary>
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

    private static void ValidateTarget(GpuDrawingDevice device, GpuDrawingTarget target)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(target);
        if (target.PixelFormat != DrawingPixelFormat.Rgba8Unorm
            || target.AlphaMode != DrawingAlphaMode.Premultiplied)
        {
            throw new ArgumentException("GPU compositing requires a linear RGBA8 premultiplied target.", nameof(target));
        }
    }

    private static void ValidateLayers(
        GpuDrawingDevice device,
        GpuDrawingTarget target,
        ReadOnlySpan<PreparedGpuLayer> layers)
    {
        for (int i = 0; i < layers.Length; i++)
        {
            PreparedGpuLayer layer = layers[i]
                ?? throw new ArgumentException($"Layer {i} is null.", nameof(layers));
            if (!ReferenceEquals(layer.Owner, device))
            {
                throw new ArgumentException($"Layer {i} belongs to another GPU drawing device.", nameof(layers));
            }

            if (layer.Image.TextureHandle == target.TextureHandle)
            {
                throw new ArgumentException("A GPU source layer cannot alias the composition target.", nameof(target));
            }

            ValidateGpuBlendMode(layer.BlendMode, i);
        }
    }

    private static void ValidateGpuBlendMode(CompositingBlendMode blendMode, int layerIndex)
    {
        if (blendMode is not (CompositingBlendMode.SourceOver or CompositingBlendMode.Additive))
        {
            throw new NotSupportedException($"GPU compositing does not support {blendMode} on layer {layerIndex}.");
        }
    }

    private static byte[] PackPixels(CompositingLayer layer)
    {
        byte[] pixels = new byte[checked(layer.Width * layer.Height * 4)];
        for (int y = 0; y < layer.Height; y++)
        {
            for (int x = 0; x < layer.Width; x++)
            {
                _ = LinearCompositor.TryApplyFilters(layer, x, y, out LinearRgba value);
                int offset = (y * layer.Width + x) * 4;
                float alpha = Math.Clamp(value.A, 0, 1);
                pixels[offset + 3] = ToByte(alpha);
                pixels[offset] = ToByte(Math.Clamp(value.R, 0, alpha));
                pixels[offset + 1] = ToByte(Math.Clamp(value.G, 0, alpha));
                pixels[offset + 2] = ToByte(Math.Clamp(value.B, 0, alpha));
            }
        }

        return pixels;
    }

    private static byte ToByte(float value) =>
        (byte)Math.Clamp((int)MathF.Round(Math.Clamp(value, 0, 1) * 255), 0, 255);
}
