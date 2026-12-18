using Aibou.Audio;
using Aibou.Content.Cooking;
using Concentus;
using Concentus.Enums;
using Concentus.Oggfile;
using Concentus.Structs;
using System.Buffers.Binary;
using NVorbis;

namespace Aibou.Cooker;

internal sealed class AudioCooker : IAssetCooker
{
    private const int OutputSampleRate = 48_000;
    private const uint DeterministicOggSerial = 0x4149424F;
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
        float[] samples = Resample(decoded.Samples, decoded.Channels, decoded.SampleRate);

        using var output = new MemoryStream();
        OpusCodecFactory.AttemptToUseNativeLibrary = false;
        using var encoder = OpusCodecFactory.CreateEncoder(OutputSampleRate, decoded.Channels, OpusApplication.OPUS_APPLICATION_AUDIO);
        encoder.Bitrate = decoded.Channels == 1 ? 64_000 : 128_000;
        encoder.Complexity = 10;
        encoder.UseVBR = false;
        var writer = new OpusOggWriteStream(encoder, output, new OpusTags(), OutputSampleRate, 5, leaveOpen: true);
        writer.WriteSamples(samples, 0, samples.Length);
        writer.Finish();

        byte[] cookedBytes = output.ToArray();
        SetDeterministicOggSerial(cookedBytes);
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

    private static float[] Resample(float[] source, int channels, int sourceRate)
    {
        int sourceFrames = source.Length / channels;
        long outputFramesLong = checked((long)Math.Round(
            (double)sourceFrames * OutputSampleRate / sourceRate,
            MidpointRounding.AwayFromZero));
        if (outputFramesLong <= 0 || outputFramesLong > MaxDecodedSamples / channels)
        {
            throw new InvalidDataException("Decoded audio duration exceeds the supported cook limit.");
        }

        int outputFrames = (int)outputFramesLong;
        var output = new float[checked(outputFrames * channels)];
        double inputPerOutput = (double)sourceRate / OutputSampleRate;
        for (int frame = 0; frame < outputFrames; frame++)
        {
            double sourcePosition = frame * inputPerOutput;
            int sourceFrame0 = Math.Min((int)sourcePosition, sourceFrames - 1);
            int sourceFrame1 = Math.Min(sourceFrame0 + 1, sourceFrames - 1);
            float blend = (float)(sourcePosition - sourceFrame0);
            for (int channel = 0; channel < channels; channel++)
            {
                float first = source[sourceFrame0 * channels + channel];
                float second = source[sourceFrame1 * channels + channel];
                output[frame * channels + channel] = first + ((second - first) * blend);
            }
        }

        return output;
    }

    private static void SetDeterministicOggSerial(Span<byte> data)
    {
        int offset = 0;
        while (offset < data.Length)
        {
            if (data.Length - offset < 27 || !data.Slice(offset, 4).SequenceEqual("OggS"u8))
            {
                throw new InvalidDataException("Opus encoder produced a malformed Ogg page.");
            }

            int segmentCount = data[offset + 26];
            int segmentTableEnd = checked(offset + 27 + segmentCount);
            if (segmentTableEnd > data.Length)
            {
                throw new InvalidDataException("Opus encoder produced a truncated Ogg segment table.");
            }

            int payloadLength = 0;
            for (int segment = offset + 27; segment < segmentTableEnd; segment++)
            {
                payloadLength = checked(payloadLength + data[segment]);
            }

            int pageEnd = checked(segmentTableEnd + payloadLength);
            if (pageEnd > data.Length)
            {
                throw new InvalidDataException("Opus encoder produced a truncated Ogg page.");
            }

            Span<byte> page = data[offset..pageEnd];
            BinaryPrimitives.WriteUInt32LittleEndian(page[14..], DeterministicOggSerial);
            page[22..26].Clear();
            BinaryPrimitives.WriteUInt32LittleEndian(page[22..], ComputeOggCrc(page));
            offset = pageEnd;
        }
    }

    private static uint ComputeOggCrc(ReadOnlySpan<byte> page)
    {
        uint crc = 0;
        foreach (byte value in page)
        {
            crc ^= (uint)value << 24;
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x80000000) != 0
                    ? (crc << 1) ^ 0x04C11DB7
                    : crc << 1;
            }
        }

        return crc;
    }

    private readonly record struct DecodedAudio(float[] Samples, int Channels, int SampleRate);
}
