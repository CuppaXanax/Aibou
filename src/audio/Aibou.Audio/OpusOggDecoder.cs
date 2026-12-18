using System.Buffers;
using System.Buffers.Binary;
using Concentus.Oggfile;
using Concentus.Structs;

namespace Aibou.Audio;

/// <summary>Decodes cooked mono or stereo Ogg Opus streams into 48 kHz PCM for platform audio devices.</summary>
public static class OpusOggDecoder
{
    private const int SampleRate = 48_000;
    private const int MaxDecodedSamples = 100_000_000;

    /// <summary>Decodes an Ogg Opus asset at 48 kHz, preserving its mono or stereo channel count.</summary>
    public static Wav16PcmData Decode(ReadOnlySpan<byte> opusBytes)
    {
        if (opusBytes.IsEmpty)
        {
            throw new InvalidDataException("Cooked Opus audio is empty.");
        }

        int channels = ReadOpusChannelCount(opusBytes);
        using var stream = new MemoryStream(opusBytes.ToArray(), writable: false);
#pragma warning disable CS0618 // OpusCodecFactory may select platform-native bindings; runtime decoding must stay managed.
        using var decoder = new OpusDecoder(SampleRate, channels);
#pragma warning restore CS0618
        var ogg = new OpusOggReadStream(decoder, stream);
        short[] samples = ArrayPool<short>.Shared.Rent(4096);
        int sampleCount = 0;
        try
        {
            while (ogg.HasNextPacket)
            {
                short[]? packetSamples = ogg.DecodeNextPacket();
                if (packetSamples is null || packetSamples.Length == 0)
                {
                    continue;
                }

                if (packetSamples.Length % channels != 0 ||
                    packetSamples.Length > MaxDecodedSamples - sampleCount)
                {
                    throw new InvalidDataException("Cooked Opus audio decoded to an invalid or oversized packet.");
                }

                int required = sampleCount + packetSamples.Length;
                if (required > samples.Length)
                {
                    int nextCapacity = Math.Min(MaxDecodedSamples, Math.Max(required, checked(samples.Length * 2)));
                    short[] previous = samples;
                    samples = ArrayPool<short>.Shared.Rent(nextCapacity);
                    previous.AsSpan(0, sampleCount).CopyTo(samples);
                    ArrayPool<short>.Shared.Return(previous);
                }

                packetSamples.AsSpan().CopyTo(samples.AsSpan(sampleCount));
                sampleCount = required;
            }

            if (sampleCount == 0)
            {
                throw new InvalidDataException($"Cooked Opus audio could not be decoded: {ogg.LastError}");
            }

            byte[] pcm = new byte[checked(sampleCount * sizeof(short))];
            for (int i = 0; i < sampleCount; i++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * sizeof(short)), samples[i]);
            }

            return new Wav16PcmData(SampleRate, channels, pcm);
        }
        finally
        {
            ArrayPool<short>.Shared.Return(samples);
        }
    }

    private static int ReadOpusChannelCount(ReadOnlySpan<byte> data)
    {
        Span<byte> opusHead = stackalloc byte[19];
        int packetLength = 0;
        int pageOffset = 0;
        while (pageOffset < data.Length)
        {
            if (data.Length - pageOffset < 27 || !data.Slice(pageOffset, 4).SequenceEqual("OggS"u8))
            {
                throw new InvalidDataException("Cooked Opus audio has a malformed Ogg page.");
            }

            int segmentCount = data[pageOffset + 26];
            int segmentTableEnd = checked(pageOffset + 27 + segmentCount);
            if (segmentTableEnd > data.Length)
            {
                throw new InvalidDataException("Cooked Opus audio has a truncated Ogg segment table.");
            }

            int payloadOffset = segmentTableEnd;
            for (int segment = pageOffset + 27; segment < segmentTableEnd; segment++)
            {
                int segmentLength = data[segment];
                if (segmentLength > 19 - packetLength || segmentLength > data.Length - payloadOffset)
                {
                    throw new InvalidDataException("Cooked Opus audio has an invalid OpusHead packet.");
                }

                data.Slice(payloadOffset, segmentLength).CopyTo(opusHead[packetLength..]);
                packetLength += segmentLength;
                payloadOffset = checked(payloadOffset + segmentLength);
                if (payloadOffset > data.Length)
                {
                    throw new InvalidDataException("Cooked Opus audio has a truncated Ogg page.");
                }

                if (segmentLength < 255)
                {
                    if (packetLength != opusHead.Length || !opusHead[..8].SequenceEqual("OpusHead"u8) ||
                        opusHead[18] != 0)
                    {
                        throw new InvalidDataException("Cooked Opus audio must use a mono/stereo OpusHead mapping.");
                    }

                    int channels = opusHead[9];
                    if (channels is < 1 or > 2)
                    {
                        throw new InvalidDataException($"Cooked Opus audio declares unsupported channel count {channels}.");
                    }

                    return channels;
                }
            }

            if (payloadOffset > data.Length)
            {
                throw new InvalidDataException("Cooked Opus audio has a truncated Ogg page.");
            }

            pageOffset = payloadOffset;
        }

        throw new InvalidDataException("Cooked Opus audio is missing its OpusHead packet.");
    }
}
