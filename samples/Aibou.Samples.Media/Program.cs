using Aibou.Plugin.FFmpeg;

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
