using System.Numerics;
using System.Runtime.InteropServices.JavaScript;
using Aibou.Animation.Vector;
using Aibou.Drawing.Software;
using Aibou.Plugin.FFmpeg;

[System.Runtime.Versioning.SupportedOSPlatform("browser")]
public static partial class ProductionProbe
{
    public static void Main() { }

    [JSExport]
    public static async Task CheckCapabilities()
    {
        if (!OperatingSystem.IsBrowser() || FfmpegMediaBackend.IsSupported)
        {
            throw new InvalidOperationException("Expected an unsupported browser process backend.");
        }

        try
        {
            await new FfmpegMediaBackend().GetCapabilitiesAsync();
        }
        catch (PlatformNotSupportedException)
        {
            return;
        }

        throw new InvalidOperationException("Browser codec discovery reported success.");
    }

    [JSExport]
    public static string Raster(int offset)
    {
        using var svg = new StreamReader(typeof(ProductionProbe).Assembly.GetManifestResourceStream("GoldenPath.svg")!);
        var symbol = VectorSvgImporter.Import(svg.ReadToEnd(), "painting");
        var movie = new VectorMovie([symbol]);
        using var device = new SoftwareDrawingDevice();
        using var target = (SoftwareDrawingTarget)device.CreateTarget(96, 64);
        using (var canvas = target.CreateCanvas())
        {
            movie.Draw("painting", canvas, offset / 24f, new Vector2(offset, 0));
        }

        return Convert.ToBase64String(target.Image.Buffer.Span);
    }
}
