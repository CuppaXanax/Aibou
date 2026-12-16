using System.Security.Cryptography;
using Aibou.Animation.MotionCapture;
using Aibou.Cinematics.Movie;
using Aibou.GameTest.Rendering;
using Aibou.Plugin.FFmpeg;
using Aibou.Samples.Production;

if (args.Length is < 2 or > 6 || (args.Length >= 3 && args[2] is not ("preview" or "1080p" or "4k" or "portrait")))
{
    Console.Error.WriteLine("Usage: Aibou.Samples.Production <avatar.vrm> <output-directory> [preview|1080p|4k|portrait] [sequence.json] [performance.aiboutake] [actor]");
    return 2;
}

if (!OperatingSystem.IsWindowsVersionAtLeast(10))
{
    throw new PlatformNotSupportedException("The D3D12 avatar sample requires Windows 10 or later.");
}

(int width, int height) = args.ElementAtOrDefault(2) switch
{
    "1080p" => (1920, 1080),
    "4k" => (3840, 2160),
    "portrait" => (1080, 1920),
    _ => (480, 270)
};
Directory.CreateDirectory(args[1]);
using var stage = new AvatarStage(args[0], (uint)width, (uint)height, measureBackground: args.Length >= 3);
if (args.Length >= 3)
{
    using var avatar = File.OpenRead(args[0]);
    string document = Path.Combine(args[1], "sequence.json");
    byte[] json = args.Length >= 4 ? File.ReadAllBytes(args[3]) :
        File.Exists(document) ? File.ReadAllBytes(document) : PortraitSequence.Author();
    byte[] art = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Academy.svg"));
    string actor = args.ElementAtOrDefault(5) ?? "Seed-san";
    MotionCaptureTake? take = null;
    string performance = "";
    if (args.Length >= 5)
    {
        using var input = File.OpenRead(args[4]);
        performance = Convert.ToHexString(SHA256.HashData(input)) + ":" + actor;
        input.Position = 0;
        take = MotionCaptureTakeCodec.Read(input);
        stage.BindPerformance(take, actor);
    }

    using var sequence = new PortraitSequence(stage, width, height, json, art);
    if (!File.Exists(document))
    {
        File.WriteAllBytes(document, json);
    }

    var options = new MovieExportOptions
    {
        OutputDirectory = Path.Combine(args[1], "frames"),
        SequenceFingerprint = "portrait-v4-" + Convert.ToHexString(SHA256.HashData(avatar)) +
            Convert.ToHexString(SHA256.HashData(json)) + Convert.ToHexString(SHA256.HashData(art)) + performance,
        AudioFingerprint = "chime-330-495-v1" + performance,
        Width = width,
        Height = height,
        FrameRate = PortraitSequence.Rate,
        FrameCount = PortraitSequence.Frames,
        CutFrames = [PortraitSequence.Cut],
        Resume = true
    };
    var exporter = new MovieExporter(sequence, PortraitSequence.CreateMix(take, actor));
    var result = exporter.Export(options);
    Console.WriteLine($"{result.RenderedFrames} rendered, {result.ResumedFrames} resumed: {result.ManifestPath}");
    var backend = new FfmpegMediaBackend();
    string movie = Path.Combine(args[1], "portrait.mp4");
    backend.EncodePngSequenceAsync(Path.Combine(options.OutputDirectory, "frame_%08d.png"), movie,
        options.FrameRate, 0, PortraitSequence.Frames, audioPath: result.AudioPath).GetAwaiter().GetResult();
    Console.WriteLine(movie);
    return 0;
}

byte[] pixels = new byte[width * height * 4];
GameTestFrameCapture? rest = null;
GameTestFrameCapture? previous = null;
foreach (var (name, yaw, blink) in new[] { ("rest", 0f, 0f), ("turn", 0.45f, 0f), ("blink", 0.45f, 1f) })
{
    stage.Render(yaw, blink, pixels);
    var frame = new GameTestFrameCapture((uint)width, (uint)height, pixels);
    if (frame.CountDistinctRgbColors() < 2 || (previous is not null && frame.MeanRgbDifference(previous) == 0))
    {
        throw new InvalidOperationException($"Empty or unchanged pose: {name}.");
    }

    rest ??= frame;
    previous = frame;
    frame.SavePng(Path.Combine(args[1], name + ".png"));
}

stage.Render(0, 0, pixels);
if (!pixels.AsSpan().SequenceEqual(rest!.RgbaPixels))
{
    throw new InvalidOperationException("Restoring the initial pose changed the output.");
}

return 0;
