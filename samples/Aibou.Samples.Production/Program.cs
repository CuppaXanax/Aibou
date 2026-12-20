using System.Security.Cryptography;
using System.Text;
using Aibou.Animation.MotionCapture;
using Aibou.Cinematics.Movie;
using Aibou.GameTest.Rendering;
using Aibou.Plugin.FFmpeg;
using Aibou.Samples.Production;

int flags = Array.FindIndex(args, arg => arg.StartsWith("--", StringComparison.Ordinal));
int? crf = null, bitrate = null;
string? preset = null;
string? profile = null, targets = null, diffusion = null, customTemplate = null;
LookdevFraming framing = LookdevFraming.Portrait;
LookdevLook? look = null;
bool ab = false;
bool highQuality = args.ElementAtOrDefault(2) == "1080p-hq";
int scale = highQuality ? 2 : 1;
int spatial = highQuality ? 2 : 1;
bool explicitScale = false, explicitSpatial = false;
int temporal = 1;
int? still = null;
if (flags >= 0)
{
    if (flags < 3 || (args.Length - flags) % 2 != 0)
    {
        throw new ArgumentException("Supply movie options as --name value after the positional arguments.");
    }

    for (int i = flags; i < args.Length; i += 2)
    {
        string value = args[i + 1];
        switch (args[i])
        {
            case "--preset":
                preset = value;
                continue;
            case "--profile":
                profile = value;
                continue;
            case "--targets":
                targets = value;
                continue;
            case "--diffusion":
                diffusion = value;
                continue;
            case "--custom-template":
                customTemplate = value;
                continue;
            case "--framing":
                framing = value switch
                {
                    "portrait" => LookdevFraming.Portrait,
                    "full" => LookdevFraming.Full,
                    _ => throw new ArgumentException($"Expected portrait or full for --framing, not {value}.")
                };
                continue;
            case "--look":
                look = value switch
                {
                    "authored" => LookdevLook.Authored,
                    "production" => LookdevLook.Production,
                    _ => throw new ArgumentException($"Expected authored or production for --look, not {value}.")
                };
                continue;
        }

        if (!int.TryParse(value, out int number))
        {
            throw new ArgumentException($"Expected an integer for {args[i]}.");
        }

        switch (args[i])
        {
            case "--scale" when number > 0:
                scale = number;
                explicitScale = true;
                break;
            case "--spatial" when number > 0:
                spatial = number;
                explicitSpatial = true;
                break;
            case "--temporal" when number > 0:
                temporal = number;
                break;
            case "--frame" when number is >= 0 and < PortraitSequence.Frames:
                still = number;
                break;
            case "--crf":
                crf = number;
                break;
            case "--bitrate":
                bitrate = number;
                break;
            case "--ab" when number is 0 or 1:
                ab = number == 1;
                break;
            default:
                throw new ArgumentException($"Invalid or conflicting option {args[i]} {value}.");
        }
    }

    args = args[..flags];
}

bool lookdev = args.ElementAtOrDefault(2) == "lookdev";
if (args.Length is < 2 or > 6 || (lookdev && args.Length != 3) ||
    (args.Length >= 3 && args[2] is not ("preview" or "1080p" or "1080p-hq" or "4k" or "portrait" or "lookdev")))
{
    Console.Error.WriteLine("Usage: Aibou.Samples.Production <avatar.vrm|.pmx> <output-directory> [preview|1080p|1080p-hq|4k|portrait|lookdev] [sequence.json] [performance.aiboutake] [actor] [--frame N] [--scale N] [--spatial N] [--temporal N] [--crf N|--bitrate bps] [--preset speed]");
    Console.Error.WriteLine("       [--targets slot|name|*[=Profile],...] [--profile MToonUnlit|MToonLit|ToonSubsurface|ToonSubsurfaceProfile|Pbr|Custom] [--diffusion skin|wax|jade|fur] [--custom-template name] [--framing portrait|full] [--ab 0|1] [--look authored|production]");
    return 2;
}

if (look is not null && !lookdev)
{
    throw new ArgumentException("--look applies to lookdev renders only.");
}

if (look == LookdevLook.Production)
{
    // Production stills are resolved from supersampled, jittered renders unless the caller chooses otherwise.
    scale = explicitScale ? scale : ProductionLook.DefaultScale;
    spatial = explicitSpatial ? spatial : ProductionLook.DefaultSpatialSamples;
}

LookdevPlan plan = LookdevPlan.Parse(profile, targets, diffusion, customTemplate);
if (plan.IsEmpty && ab)
{
    throw new ArgumentException("--ab 1 compares the authored look against --targets; pass --targets.");
}

if (!OperatingSystem.IsWindowsVersionAtLeast(10))
{
    throw new PlatformNotSupportedException("The D3D12 avatar sample requires Windows 10 or later.");
}

(int width, int height) = args.ElementAtOrDefault(2) switch
{
    "1080p" or "1080p-hq" => (1920, 1080),
    "4k" => (3840, 2160),
    "portrait" => (1080, 1920),
    "lookdev" => (540, 960),
    _ => (480, 270)
};
if (highQuality)
{
    preset ??= "slow";
    if (bitrate is null)
    {
        crf ??= 15;
    }
}

FfmpegMediaBackend.ValidateVideoEncoding(crf, bitrate, preset);
int renderWidth = checked(width * scale);
int renderHeight = checked(height * scale);
_ = checked(renderWidth * renderHeight * 4);
Directory.CreateDirectory(args[1]);
if (lookdev)
{
    return Lookdev.Run(args[0], args[1], width, height, scale, spatial, plan, framing, ab, look ?? LookdevLook.Authored);
}

using var stage = new AvatarStage(args[0], (uint)renderWidth, (uint)renderHeight, cinematic: args.Length >= 3);
if (!plan.IsEmpty)
{
    plan.Validate(stage.Slots);
    Console.WriteLine($"{stage.ApplyProfiles(plan)} primitive(s) use {plan.Fingerprint()}");
}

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

    using var sequence = new PortraitSequence(stage, renderWidth, renderHeight, json, art);
    if (!File.Exists(document))
    {
        File.WriteAllBytes(document, json);
    }

    var options = new MovieExportOptions
    {
        OutputDirectory = Path.Combine(args[1], "frames"),
        // Authored renders keep the v8 fingerprint so existing baselines resume; profiled renders never collide with them.
        SequenceFingerprint = "portrait-v8-" + Convert.ToHexString(SHA256.HashData(avatar)) +
            Convert.ToHexString(SHA256.HashData(json)) + Convert.ToHexString(SHA256.HashData(art)) + performance +
            (plan.IsEmpty ? "" : "-look:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(plan.Fingerprint())))),
        AudioFingerprint = "chime-330-495-v1" + performance,
        Width = width,
        Height = height,
        RenderScale = scale,
        SpatialSamples = spatial,
        Supersampling = temporal,
        FrameRate = PortraitSequence.Rate,
        StartFrame = still ?? 0,
        FrameCount = still.HasValue ? 1 : PortraitSequence.Frames,
        CutFrames = still is null or PortraitSequence.Cut ? [PortraitSequence.Cut] : [],
        Resume = true
    };
    var exporter = new MovieExporter(sequence, PortraitSequence.CreateMix(take, actor));
    var result = exporter.Export(options);
    Console.WriteLine($"{result.RenderedFrames} rendered, {result.ResumedFrames} resumed: {result.ManifestPath}");
    if (still.HasValue)
    {
        Console.WriteLine(result.FramePaths[0]);
        return 0;
    }
    var backend = new FfmpegMediaBackend();
    string movie = Path.Combine(args[1], "portrait.mp4");
    backend.EncodePngSequenceAsync(Path.Combine(options.OutputDirectory, "frame_%08d.png"), movie,
        options.FrameRate, 0, PortraitSequence.Frames, crf, bitrate, preset, audioPath: result.AudioPath).GetAwaiter().GetResult();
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
