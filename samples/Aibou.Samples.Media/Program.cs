using System.Diagnostics;
using System.Numerics;
using Aibou.Compositing;
using Aibou.Core.Time;
using Aibou.Media;
using Aibou.Plugin.FFmpeg;
using Aibou.Surfaces;

string outputDirectory = args.Length > 0 ? args[0] : Path.Combine(Environment.CurrentDirectory, "media-output");
Directory.CreateDirectory(outputDirectory);
string rawPcm = Path.Combine(outputDirectory, "tone.s16le");
string wav = Path.Combine(outputDirectory, "tone.wav");
string decodedPcm = Path.Combine(outputDirectory, "decoded.s16le");
string framePattern = Path.Combine(outputDirectory, "shot-%03d.png");
string movie = Path.Combine(outputDirectory, "shot.mp4");
const int sampleRate = 48_000;
const int sampleFrames = sampleRate / 2;

using (var writer = new BinaryWriter(File.Create(rawPcm)))
{
    for (int frame = 0; frame < sampleFrames; frame++)
    {
        short sample = (short)(Math.Sin(2 * Math.PI * 440 * frame / sampleRate) * short.MaxValue * 0.2);
        writer.Write(sample);
        writer.Write(sample);
    }
}

var backend = new FfmpegMediaBackend();
await backend.EncodePcmAsync(rawPcm, wav, sampleRate, channels: 2, codec: "pcm_s16le");
await backend.DecodeAudioToPcmAsync(wav, decodedPcm, sampleRate, channels: 2);
Console.WriteLine($"Encoded {sampleFrames} stereo sample frames and decoded {new FileInfo(decodedPcm).Length / 4} frames.");

if (args.Length > 1)
{
    var video = await backend.OpenVideoAsync(args[1]);
    var metadata = video.Metadata;
    var theater = new SurfaceCompositor();
    var screen = new PixelSurface(new SurfaceId(1), "theater", metadata.Width, metadata.Height);
    var size = new Vector2(4, 4f * metadata.Height / metadata.Width);
    var layer = SurfaceLayer.CreateWorld3D(screen, new(new(0, 0, -3), Quaternion.Identity, size));
    theater.AddLayer(layer);
    if (!theater.TryHitTest3D(Vector3.Zero, -Vector3.UnitZ, out var hit) || hit.Layer != layer)
    {
        throw new InvalidOperationException("Could not select the theater screen.");
    }

    for (int i = 0; i < (metadata.FrameCount > 0 ? Math.Min(12, metadata.FrameCount) : 1); i++)
    {
        using var frame = await video.ReadFrameAsync(i);
        MediaPlate.PresentSrgb(frame, screen);
        Console.WriteLine($"{screen.Name} v{screen.Version}: PTS={frame.Timestamp.PresentationTicks} at {frame.Timestamp.Rate}");
    }

    await File.WriteAllBytesAsync(Path.Combine(outputDirectory, "screen-linear.rgba"), screen.ReadRgba8Pixels().ToArray());
}

await RunFfmpegAsync(
    "-f", "lavfi", "-i", "testsrc=size=64x64:rate=24:duration=0.5",
    "-start_number", "12", "-frames:v", "12", framePattern);
await backend.EncodePngSequenceAsync(
    framePattern,
    movie,
    new FrameRate(24),
    startNumber: 12,
    frameCount: 12,
    videoCodec: "mpeg4",
    audioPath: wav);

FfmpegAudioSource audio = await backend.OpenAudioAsync(wav);
using MediaBuffer audioBlock = await audio.ReadAtAsync(TimeSpan.FromMilliseconds(125), sampleFrameCount: 1_200);
FfmpegVideoSource generatedVideo = await backend.OpenVideoAsync(movie);
using MediaBuffer videoFrame = await generatedVideo.ReadFrameAsync(
    6,
    FfmpegVideoColorSpace.Bt709,
    FfmpegVideoColorRange.Limited);
Console.WriteLine($"Encoded {sampleFrames} sample frames to {movie}; audio seek PTS {audioBlock.Timestamp.PresentationTicks}, video PTS {videoFrame.Timestamp.PresentationTicks}.");

static async Task RunFfmpegAsync(params string[] arguments)
{
    var startInfo = new ProcessStartInfo("ffmpeg")
    {
        UseShellExecute = false,
        RedirectStandardError = true,
        CreateNoWindow = true
    };
    startInfo.ArgumentList.Add("-hide_banner");
    startInfo.ArgumentList.Add("-v");
    startInfo.ArgumentList.Add("error");
    startInfo.ArgumentList.Add("-y");
    foreach (string argument in arguments)
    {
        startInfo.ArgumentList.Add(argument);
    }

    using Process process = Process.Start(startInfo)
        ?? throw new InvalidOperationException("Could not start FFmpeg to generate the sample image sequence.");
    string diagnostics = await process.StandardError.ReadToEndAsync();
    await process.WaitForExitAsync();
    if (process.ExitCode != 0)
    {
        throw new InvalidOperationException($"FFmpeg image-sequence generation failed: {diagnostics}");
    }
}
