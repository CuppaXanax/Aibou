using Aibou.Drawing;
using Aibou.Drawing.Software;
using Aibou.Cinematics.Movie;

namespace Aibou.Animation.Vector;

/// <summary>Renders frame previews through the managed software drawing backend.</summary>
public static class VectorPreviewRenderer
{
    /// <summary>Renders a frame callback to an immutable, tightly packed straight-alpha RGBA8 image.</summary>
    /// <param name="width">Output width in pixels.</param>
    /// <param name="height">Output height in pixels.</param>
    /// <param name="frame">Zero-based frame passed to <paramref name="drawFrame"/>.</param>
    /// <param name="drawFrame">Draws the selected frame to the supplied canvas.</param>
    /// <param name="background">Background cleared before drawing; defaults to transparent.</param>
    public static VectorInspectionImage RenderFrameRgba8(
        int width,
        int height,
        int frame,
        Action<IDrawingCanvas, int> drawFrame,
        DrawingColor? background = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        ArgumentNullException.ThrowIfNull(drawFrame);
        ValidateDimensions(width, height);

        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = NewTarget(device, width, height);
        using (SoftwareDrawingCanvas canvas = device.BeginDraw(target))
        {
            canvas.Clear(background ?? DrawingColor.Transparent);
            drawFrame(canvas, frame);
        }

        return CopyStraightRgba8(target.Image);
    }

    /// <summary>
    /// Renders the selected frame with tinted neighboring exposures and writes the result as PNG.
    /// The callback owns frame selection and should draw the requested zero-based frame to the supplied canvas.
    /// </summary>
    public static void WriteOnionSkinPng(
        Stream destination,
        int frame,
        int width,
        int height,
        Action<IDrawingCanvas, int> drawFrame,
        VectorOnionSkinOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(drawFrame);
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        ValidateDimensions(width, height);
        options ??= new VectorOnionSkinOptions();
        ValidateOnionOptions(options);

        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget output = NewTarget(device, width, height);
        using (SoftwareDrawingCanvas outputCanvas = device.BeginDraw(output))
        {
            outputCanvas.Clear(options.Background);
            for (int distance = options.PreviousFrames; distance >= 1; distance--)
            {
                int offset = checked(distance * options.FrameStep);
                if (frame >= offset)
                {
                    DrawTintedExposure(device, outputCanvas, width, height, frame - offset, options.PreviousTint, options.Opacity, drawFrame);
                }
            }

            for (int distance = options.NextFrames; distance >= 1; distance--)
            {
                int offset = checked(distance * options.FrameStep);
                DrawTintedExposure(device, outputCanvas, width, height, checked(frame + offset), options.NextTint, options.Opacity, drawFrame);
            }

            drawFrame(outputCanvas, frame);
        }

        WritePng(destination, output.Image);
    }

    /// <summary>Renders the supplied frame indices into a contact sheet PNG.</summary>
    public static void WriteContactSheetPng(
        Stream destination,
        IReadOnlyList<int> frames,
        Action<IDrawingCanvas, int> drawFrame,
        VectorContactSheetOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(drawFrame);
        options ??= new VectorContactSheetOptions();
        ValidateContactOptions(options);
        if (frames.Count == 0)
        {
            throw new ArgumentException("At least one frame is required.", nameof(frames));
        }

        for (int i = 0; i < frames.Count; i++)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(frames[i]);
        }

        int columns = Math.Min(options.Columns, frames.Count);
        int rows = checked((frames.Count + columns - 1) / columns);
        int width = checked(columns * options.CellWidth + (columns + 1) * options.Spacing);
        int height = checked(rows * options.CellHeight + (rows + 1) * options.Spacing);
        ValidateDimensions(width, height);

        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget sheet = NewTarget(device, width, height);
        using (SoftwareDrawingCanvas sheetCanvas = device.BeginDraw(sheet))
        {
            sheetCanvas.Clear(options.Background);
            for (int i = 0; i < frames.Count; i++)
            {
                using SoftwareDrawingTarget thumbnail = NewTarget(device, options.CellWidth, options.CellHeight);
                using (SoftwareDrawingCanvas thumbnailCanvas = device.BeginDraw(thumbnail))
                {
                    thumbnailCanvas.Clear(DrawingColor.Transparent);
                    drawFrame(thumbnailCanvas, frames[i]);
                }

                int x = options.Spacing + (i % columns) * (options.CellWidth + options.Spacing);
                int y = options.Spacing + (i / columns) * (options.CellHeight + options.Spacing);
                sheetCanvas.DrawImage(thumbnail.Image,
                    new DrawingRect(0, 0, options.CellWidth, options.CellHeight),
                    new DrawingRect(x, y, options.CellWidth, options.CellHeight));
            }
        }

        WritePng(destination, sheet.Image);
    }

    private static void DrawTintedExposure(
        SoftwareDrawingDevice device,
        SoftwareDrawingCanvas destination,
        int width,
        int height,
        int frame,
        DrawingColor tint,
        float opacity,
        Action<IDrawingCanvas, int> drawFrame)
    {
        using SoftwareDrawingTarget exposure = NewTarget(device, width, height);
        using (SoftwareDrawingCanvas canvas = device.BeginDraw(exposure))
        {
            canvas.Clear(DrawingColor.Transparent);
            drawFrame(canvas, frame);
        }

        Span<byte> pixels = exposure.Image.Buffer.Span;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            float sourceAlpha = pixels[i + 3] / 255f;
            float alpha = sourceAlpha * opacity * tint.A;
            pixels[i] = ToByte(tint.R * alpha);
            pixels[i + 1] = ToByte(tint.G * alpha);
            pixels[i + 2] = ToByte(tint.B * alpha);
            pixels[i + 3] = ToByte(alpha);
        }

        destination.DrawImage(exposure.Image,
            new DrawingRect(0, 0, width, height),
            new DrawingRect(0, 0, width, height));
    }

    private static SoftwareDrawingTarget NewTarget(SoftwareDrawingDevice device, int width, int height) =>
        (SoftwareDrawingTarget)device.CreateTarget(width, height, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Premultiplied);

    private static byte ToByte(float value) => (byte)Math.Clamp((int)MathF.Round(Math.Clamp(value, 0, 1) * 255), 0, 255);

    private static void WritePng(Stream destination, SoftwareDrawingImage image)
    {
        float[] rgba = new float[checked(image.Width * image.Height * 4)];
        ReadOnlySpan<byte> pixels = image.Buffer.Span;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            float alpha = pixels[i + 3] / 255f;
            rgba[i] = alpha == 0 ? 0 : pixels[i] / 255f / alpha;
            rgba[i + 1] = alpha == 0 ? 0 : pixels[i + 1] / 255f / alpha;
            rgba[i + 2] = alpha == 0 ? 0 : pixels[i + 2] / 255f / alpha;
            rgba[i + 3] = alpha;
        }

        MovieImageWriter.WritePng(destination, rgba, image.Width, image.Height);
    }

    private static VectorInspectionImage CopyStraightRgba8(SoftwareDrawingImage image)
    {
        byte[] pixels = image.Buffer.ToArray();
        for (int i = 0; i < pixels.Length; i += 4)
        {
            byte alpha = pixels[i + 3];
            if (alpha == 0)
            {
                pixels[i] = pixels[i + 1] = pixels[i + 2] = 0;
                continue;
            }

            pixels[i] = ToByte(pixels[i] / (float)alpha);
            pixels[i + 1] = ToByte(pixels[i + 1] / (float)alpha);
            pixels[i + 2] = ToByte(pixels[i + 2] / (float)alpha);
        }

        return new VectorInspectionImage(image.Width, image.Height, pixels);
    }

    private static void ValidateDimensions(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        _ = checked(width * height * 4);
    }

    private static void ValidateOnionOptions(VectorOnionSkinOptions options)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(options.PreviousFrames);
        ArgumentOutOfRangeException.ThrowIfNegative(options.NextFrames);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.FrameStep);
        if (!float.IsFinite(options.Opacity) || options.Opacity is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Opacity must be finite and between zero and one.");
        }
    }

    private static void ValidateContactOptions(VectorContactSheetOptions options)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Columns);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.CellWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.CellHeight);
        ArgumentOutOfRangeException.ThrowIfNegative(options.Spacing);
    }
}
