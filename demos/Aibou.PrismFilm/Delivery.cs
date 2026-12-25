using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Cinematics.Movie;
using Aibou.Compositing;
using Aibou.Rendering;
using Aibou.Rendering.Reference;

namespace PrismFilm;

internal static class Delivery
{
    internal static void Write(string path, PathLayers[] image, int width, int height, bool final, bool aovs)
    {
        void Exr(string suffix, Func<PathLayers, Vector3> channel)
        {
            using var stream = File.Create(path + suffix + ".exr");
            LinearImageExport.WriteExrHalf(stream, Array.ConvertAll(image, p => channel(p)), width, height);
        }
        if (final || aovs)
        {
            Exr("", p => p.Beauty);
        }
        if (aovs)
        {
            Exr("-key", p => p.LightGroup);
            Exr("-other", p => p.OtherLights);
            Exr("-albedo", p => p.Albedo);
            Exr("-normal", p => p.Normal);
            Exr("-depth", p => new Vector3(p.Depth));
            Exr("-pip", p => new Vector3(p.Mask));
        }

        var other = new LinearRgba[image.Length];
        var key = new LinearRgba[image.Length];
        Parallel.For(0, height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                var center = image[i];
                Vector3 fill = default;
                Vector3 light = default;
                float total = 0;
                // Filter across tile boundaries but not across silhouette or material changes.
                for (int v = Math.Max(0, y - 3); v <= Math.Min(height - 1, y + 3); v++)
                {
                    for (int u = Math.Max(0, x - 3); u <= Math.Min(width - 1, x + 3); u++)
                    {
                        var p = image[v * width + u];
                        float d = (u - x) * (u - x) + (v - y) * (v - y);
                        float w = MathF.Exp(-0.1f * d - 12 * Vector3.DistanceSquared(center.Normal, p.Normal)
                            - 35 * Vector3.DistanceSquared(center.Albedo, p.Albedo) - 6 * MathF.Abs(center.Depth - p.Depth));
                        fill += p.OtherLights * w;
                        light += p.LightGroup * w;
                        total += w;
                    }
                }
                fill *= (0.62f + 0.38f * center.Mask) / total;
                light *= (0.68f + 0.44f * center.Mask) / total;
                other[i] = new(fill.X, fill.Y, fill.Z, 1);
                key[i] = new(light.X, light.Y, light.Z, 1);
            }
        });
        var composite = LinearCompositor.Compose([
            new(width, height, other, Matrix3x2.Identity),
            new(width, height, key, Matrix3x2.Identity, blendMode: CompositingBlendMode.Additive)
        ], width, height);
        var rgba = MemoryMarshal.Cast<LinearRgba, float>(composite.AsSpan());
        var imaging = new PhysicalImagingSettings { FNumber = 2, ExposureTimeSeconds = 1d / 48, Iso = 800 };
        imaging.MoviePngDisplayTransform(rgba, width, height);
        using var png = File.Create(path + ".png");
        MovieImageWriter.WritePng(png, rgba, width, height);
    }

    internal static void Encode(string output, int first, int count)
    {
        Soundtrack.Write(Path.Combine(output, "pip.wav"), first, count);
        var info = new ProcessStartInfo("ffmpeg")
        {
            UseShellExecute = false,
            WorkingDirectory = output,
            ArgumentList =
            {
                "-v", "error", "-y", "-framerate", $"{LanternShot.FramesPerSecond}", "-start_number", $"{first}",
                "-i", "pip-%04d.png", "-i", "pip.wav", "-t", FormattableString.Invariant($"{count / (double)LanternShot.FramesPerSecond:F8}"),
                "-c:v", "libx264", "-crf", "16", "-pix_fmt", "yuv420p", "-c:a", "aac", "-movflags", "+faststart", "pip.mp4"
            }
        };
        using var encoder = Process.Start(info) ?? throw new InvalidOperationException("Could not start FFmpeg.");
        encoder.WaitForExit();
        if (encoder.ExitCode != 0)
        {
            throw new InvalidOperationException($"FFmpeg failed with exit code {encoder.ExitCode}.");
        }
    }
}
