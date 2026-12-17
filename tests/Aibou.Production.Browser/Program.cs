using System.Net;
using System.Numerics;
using System.Runtime.InteropServices.JavaScript;
using Aibou.Animation.MotionCapture;
using Aibou.Animation.Vector;
using Aibou.Cinematics.Vector.Movie;
using Aibou.Core.Time;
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
            throw new InvalidOperationException("Browser codec discovery reported success.");
        }
        catch (PlatformNotSupportedException)
        {
            // The desktop process provider must reject capability discovery.
        }

        var draft = new VectorDocument
        {
            Width = 4, Height = 4,
            Symbols = [new() { Id = "face", Layers = [new() { Id = "eye", Cels =
                [new() { Id = "open", Path = "M0 0H4V4H0Z" }, new() { Id = "blink", Frame = 1 }] }] }],
            Shots = [new() { Id = "cut", Symbol = "face", Frames = 2 }]
        };
        var player = new VectorDocumentPlayer(VectorDocument.Deserialize(draft.Serialize()));
        using var device = new SoftwareDrawingDevice();
        using var target = (SoftwareDrawingTarget)device.CreateTarget(4, 4);
        foreach (int index in new[] { 0, 1, 0 })
        {
            using (var canvas = target.CreateCanvas())
            {
                canvas.Clear(Aibou.Drawing.DrawingColor.Transparent);
                player.Draw(canvas, "cut", index);
            }
            if (target.Image.Buffer.Span[23] != (index == 0 ? 255 : 0))
            {
                throw new InvalidOperationException("Document exposure seek failed.");
            }
        }
        try
        {
            VectorMovieExport.Render(draft, ".", "output", player.Draw);
            throw new InvalidOperationException("Browser process encoding reported success.");
        }
        catch (PlatformNotSupportedException)
        {
            // Playback works in the browser; desktop process encoding does not.
        }

        FrameRate rate = new(60);
        await using var receiver = new UdpMotionCaptureReceiver(new IPEndPoint(IPAddress.Loopback, 0),
            "actor", "device", 0, new CaptureClockMapping("device", 0, rate, 0), rate, 2, rate, static () => 0);
        try
        {
            await receiver.RunAsync();
        }
        catch (PlatformNotSupportedException)
        {
            return;
        }

        throw new InvalidOperationException("Browser raw UDP capture reported success.");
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
