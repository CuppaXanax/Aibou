using System.Buffers.Binary;
using Concentus.Oggfile;
using Concentus.Structs;

namespace Aibou.Audio;

/// <summary>Decodes cooked Ogg Opus streams into interleaved stereo PCM for platform audio devices.</summary>
public static class OpusOggDecoder
{
    /// <summary>Decodes an Ogg Opus asset at 48 kHz into 16-bit stereo PCM.</summary>
    public static Wav16PcmData Decode(ReadOnlySpan<byte> opusBytes)
    {
        if (opusBytes.IsEmpty)
        {
            throw new InvalidDataException("Cooked Opus audio is empty.");
        }

        using var stream = new MemoryStream(opusBytes.ToArray(), writable: false);
#pragma warning disable CS0618 // OpusCodecFactory may select platform-native bindings; runtime decoding must stay managed.
        using var decoder = new OpusDecoder(48_000, 2);
#pragma warning restore CS0618
        var ogg = new OpusOggReadStream(decoder, stream);
        var samples = new List<short>();
        while (ogg.HasNextPacket)
        {
            short[] packetSamples = ogg.DecodeNextPacket();
            if (packetSamples.Length % 2 != 0)
            {
                throw new InvalidDataException("Cooked Opus audio decoded to an invalid stereo packet.");
            }

            if (packetSamples.Length > int.MaxValue - samples.Count)
            {
                throw new InvalidDataException("Cooked Opus audio exceeds the maximum supported decoded size.");
            }

            samples.AddRange(packetSamples);
        }

        if (samples.Count == 0)
        {
            throw new InvalidDataException($"Cooked Opus audio could not be decoded: {ogg.LastError}");
        }

        byte[] pcm = new byte[checked(samples.Count * sizeof(short))];
        for (int i = 0; i < samples.Count; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * sizeof(short)), samples[i]);
        }

        return new Wav16PcmData(48_000, 2, pcm);
    }
}
