using Aibou.Audio;
using Aibou.Content.Cooking;
using Concentus;
using Concentus.Enums;
using Concentus.Oggfile;
using Concentus.Structs;
using NVorbis;

namespace Aibou.Cooker;

internal sealed class AudioCooker : IAssetCooker
{
    private const int OutputSampleRate = 48_000;
    private const int OutputChannels = 2;
    private const int OutputBitrate = 128_000;
    private const int MaxDecodedSamples = 100_000_000;

    public string Name => nameof(AudioCooker);
    public string AssetType => "audio";
    public int Version => 1;

    public bool CanCook(string sourcePath) =>
        Path.GetExtension(sourcePath).ToLowerInvariant() is ".wav" or ".ogg";

    public string GetCookedRelativePath(string sourceRelativePath) =>
        Path.ChangeExtension(sourceRelativePath, ".opus").Replace('\\', '/');

    public IReadOnlyList<AssetCookDependency> GetDependencies(ReadOnlySpan<byte> sourceBytes) => [];

    public async ValueTask<AssetCookResult> CookAsync(
        AssetCookContext context,
        CancellationToken cancellationToken = default)
    {
        byte[] sourceBytes = await File.ReadAllBytesAsync(context.SourcePath, cancellationToken).ConfigureAwait(false);
        DecodedAudio decoded = Path.GetExtension(context.SourceRelativePath).Equals(".wav", StringComparison.OrdinalIgnoreCase)
            ? DecodeWave(context.SourceRelativePath, sourceBytes)
            : DecodeVorbis(context.SourceRelativePath, sourceBytes);
        float[] samples = ResampleToStereo(decoded.Samples, decoded.Channels, decoded.SampleRate);

        using var output = new MemoryStream();
        OpusCodecFactory.AttemptToUseNativeLibrary = false;
        using var encoder = OpusCodecFactory.CreateEncoder(OutputSampleRate, OutputChannels, OpusApplication.OPUS_APPLICATION_AUDIO);
        encoder.Bitrate = OutputBitrate;
        encoder.Complexity = 10;
        encoder.UseVBR = false;
        var writer = new OpusOggWriteStream(encoder, output, new OpusTags(), OutputSampleRate, 5, leaveOpen: true);
        writer.WriteSamples(samples, 0, samples.Length);
        writer.Finish();

        byte[] cookedBytes = output.ToArray();
        await File.WriteAllBytesAsync(context.OutputPath, cookedBytes, cancellationToken).ConfigureAwait(false);
        return new AssetCookResult(
            context.SourceRelativePath,
            context.OutputRelativePath,
            sourceBytes.LongLength,
            cookedBytes.LongLength,
            false,
            Name,
            AlignmentBytes: 16);
    }

    private static DecodedAudio DecodeWave(string path, byte[] bytes)
    {
        try
        {
            Wav16PcmData decoded = Wav16PcmDecoder.Decode(bytes);
            return new DecodedAudio(decoded.ToInterleavedFloat32(), decoded.Channels, decoded.SampleRate);
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException)
        {
            throw new InvalidDataException(
                $"Audio '{path}' must be an uncompressed 16-bit PCM WAV with one or two channels.",
                exception);
        }
    }

    private static DecodedAudio DecodeVorbis(string path, byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = new VorbisReader(stream, closeOnDispose: false);
            if (reader.Channels is < 1 or > 2 || reader.SampleRate <= 0)
            {
                throw new InvalidDataException("Only mono or stereo Vorbis with a positive sample rate is supported.");
            }

            var decoded = new List<float>();
            var chunk = new float[8192 * reader.Channels];
            int read;
            while ((read = reader.ReadSamples(chunk, 0, chunk.Length)) > 0)
            {
                if (read > MaxDecodedSamples - decoded.Count)
                {
                    throw new InvalidDataException($"Decoded audio exceeds the {MaxDecodedSamples} sample cook limit.");
                }

                decoded.AddRange(chunk.AsSpan(0, read).ToArray());
            }

            if (decoded.Count == 0 || decoded.Count % reader.Channels != 0)
            {
                throw new InvalidDataException("Vorbis audio contains no complete sample frames.");
            }

            return new DecodedAudio(decoded.ToArray(), reader.Channels, reader.SampleRate);
        }
        catch (Exception exception) when (exception is not OperationCanceledException && exception is not OutOfMemoryException)
        {
            throw new InvalidDataException(
                $"Audio '{path}' is not a supported mono or stereo Ogg Vorbis stream.",
                exception);
        }
    }

    private static float[] ResampleToStereo(float[] source, int channels, int sourceRate)
    {
        int sourceFrames = source.Length / channels;
        long outputFramesLong = checked((long)Math.Round(
            (double)sourceFrames * OutputSampleRate / sourceRate,
            MidpointRounding.AwayFromZero));
        if (outputFramesLong <= 0 || outputFramesLong > MaxDecodedSamples / OutputChannels)
        {
            throw new InvalidDataException("Decoded audio duration exceeds the supported cook limit.");
        }

        int outputFrames = (int)outputFramesLong;
        var output = new float[checked(outputFrames * OutputChannels)];
        double inputPerOutput = (double)sourceRate / OutputSampleRate;
        for (int frame = 0; frame < outputFrames; frame++)
        {
            double sourcePosition = frame * inputPerOutput;
            int sourceFrame0 = Math.Min((int)sourcePosition, sourceFrames - 1);
            int sourceFrame1 = Math.Min(sourceFrame0 + 1, sourceFrames - 1);
            float blend = (float)(sourcePosition - sourceFrame0);
            float left0 = source[sourceFrame0 * channels];
            float right0 = channels == 1 ? left0 : source[sourceFrame0 * channels + 1];
            float left1 = source[sourceFrame1 * channels];
            float right1 = channels == 1 ? left1 : source[sourceFrame1 * channels + 1];
            output[frame * 2] = left0 + ((left1 - left0) * blend);
            output[frame * 2 + 1] = right0 + ((right1 - right0) * blend);
        }

        return output;
    }

    private readonly record struct DecodedAudio(float[] Samples, int Channels, int SampleRate);
}
