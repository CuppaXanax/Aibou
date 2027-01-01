using System.Diagnostics;
using Aibou.GameTest.Rendering;
using StbImageSharp;

namespace Aibou.Modeling.Studio;

/// <summary>Square RGBA8 studio photograph and aligned drawing comparisons.</summary>
public sealed class Photo(int size, byte[] pixels)
{
    /// <summary>Width and height of the square image in pixels.</summary>
    public int Size => size;
    /// <summary>RGBA8 image bytes in top-to-bottom row order.</summary>
    public byte[] Pixels => pixels;
    /// <summary>Writes an opaque PNG.</summary>
    public void Save(string path) => new GameTestFrameCapture((uint)size, (uint)size, pixels).SavePng(path);

    /// <summary>Measures a silhouette row relative to the top-left background. Empty rows return (-1, -1).</summary>
    public (int Left, int Right) SpanAt(int row, int tolerance = 24)
    {
        if ((uint)row >= size)
        {
            throw new ArgumentOutOfRangeException(nameof(row));
        }
        int left = -1;
        int right = -1;
        for (int x = 0; x < size; x++)
        {
            int i = (row * size + x) * 4;
            int difference = Math.Max(Math.Abs(pixels[i] - pixels[0]),
                Math.Max(Math.Abs(pixels[i + 1] - pixels[1]), Math.Abs(pixels[i + 2] - pixels[2])));
            if (difference > tolerance)
            {
                if (left < 0)
                {
                    left = x;
                }
                right = x;
            }
        }
        return (left, right);
    }

    /// <summary>Convert a local WebP once. The destination should be in an ignored output folder.</summary>
    public static string ConvertSheet(string source, string destination)
    {
        if (!File.Exists(source))
        {
            throw new FileNotFoundException("Drawing not found.", source);
        }
        if (File.Exists(destination) && File.GetLastWriteTimeUtc(destination) >= File.GetLastWriteTimeUtc(source))
        {
            return destination;
        }
        ProcessStartInfo converter = new("ffmpeg") { UseShellExecute = false };
        foreach (string value in new[] { "-loglevel", "error", "-nostdin", "-y", "-threads", "1", "-i", source, "-threads", "1", destination })
        {
            converter.ArgumentList.Add(value);
        }
        using Process process = Process.Start(converter) ?? throw new IOException("Could not run ffmpeg.");
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new IOException($"Could not convert {source}.");
        }
        return destination;
    }

    /// <summary>Crop around the drawing's measured optical centre; span is the view height in drawing pixels.</summary>
    public static Photo Crop(string path, int width, double x, double y, double span, bool mirror = false)
    {
        using FileStream stream = File.OpenRead(path);
        ImageResult image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
        byte[] data = new byte[checked(width * width * 4)];
        double step = span / width;
        for (int j = 0; j < width; j++)
        {
            double v = Math.Clamp(y + (j + .5 - width * .5) * step - .5, 0, image.Height - 1.001);
            for (int i = 0; i < width; i++)
            {
                double u = Math.Clamp(x + (i + .5 - width * .5) * step * (mirror ? -1 : 1) - .5, 0, image.Width - 1.001);
                int src = 4 * ((int)v * image.Width + (int)u);
                int dst = 4 * (j * width + i);
                for (int k = 0; k < 3; k++)
                {
                    int a = src + k;
                    int b = src + image.Width * 4 + k;
                    data[dst + k] = (byte)double.Lerp(double.Lerp(image.Data[a], image.Data[a + 4], u % 1),
                        double.Lerp(image.Data[b], image.Data[b + 4], u % 1), v % 1);
                }
                data[dst + 3] = 255;
            }
        }
        return new(width, data);
    }

    /// <summary>Drawing, render and 50% overlay in one PNG. Returns mean absolute RGB difference in byte levels.</summary>
    public double Compare(Photo drawing, string path)
    {
        if (drawing.Size != size)
        {
            throw new ArgumentException("Drawing must be aligned to the photograph.", nameof(drawing));
        }
        byte[] triptych = new byte[checked(pixels.Length * 3)];
        long error = 0;
        for (int i = 0; i < pixels.Length; i++)
        {
            int row = i / (4 * size);
            int o = i + row * 8 * size;
            triptych[o] = drawing.Pixels[i];
            triptych[o + 4 * size] = pixels[i];
            triptych[o + 8 * size] = (byte)((pixels[i] + drawing.Pixels[i]) / 2);
            if (i % 4 != 3)
            {
                error += Math.Abs(pixels[i] - drawing.Pixels[i]);
            }
        }
        new GameTestFrameCapture((uint)(3 * size), (uint)size, triptych).SavePng(path);
        return (double)error / (3 * size * size);
    }
}
