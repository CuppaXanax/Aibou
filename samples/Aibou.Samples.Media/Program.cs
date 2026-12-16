using System.Numerics;
using Aibou.Compositing;
using Aibou.Plugin.FFmpeg;
using Aibou.Surfaces;

string outputDirectory = args.Length > 0 ? args[0] : Path.Combine(Environment.CurrentDirectory, "media-output");
Directory.CreateDirectory(outputDirectory);
string rawPcm = Path.Combine(outputDirectory, "tone.s16le");
string wav = Path.Combine(outputDirectory, "tone.wav");
string decodedPcm = Path.Combine(outputDirectory, "decoded.s16le");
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
