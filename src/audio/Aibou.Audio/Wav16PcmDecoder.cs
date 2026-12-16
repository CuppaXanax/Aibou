using System.Buffers.Binary;

namespace Aibou.Audio;

/// <summary>
/// Decodes standard RIFF/WAVE 16-bit linear PCM byte spans and encodes silent PCM WAV buffers for testing.
/// </summary>
public static class Wav16PcmDecoder
{
    private const uint RiffTag = 0x46464952u; // "RIFF"
    private const uint WaveTag = 0x45564157u; // "WAVE"
    private const uint FmtTag = 0x20746D66u;  // "fmt "
    private const uint DataTag = 0x61746164u; // "data"

    /// <summary>
    /// Parses a RIFF/WAVE 16-bit signed PCM buffer into a <see cref="Wav16PcmData"/> instance.
    /// </summary>
    public static Wav16PcmData Decode(ReadOnlySpan<byte> wavBytes)
    {
        if (wavBytes.Length < 44)
        {
            throw new InvalidDataException("WAV buffer is too short to contain a valid RIFF/WAVE header.");
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(wavBytes[0..4]) != RiffTag ||
            BinaryPrimitives.ReadUInt32LittleEndian(wavBytes[8..12]) != WaveTag)
        {
            throw new InvalidDataException("Input data is not a valid RIFF/WAVE file.");
        }

        bool foundFmt = false;
        int sampleRate = 0;
        int channels = 0;
        byte[]? pcmBytes = null;

        int offset = 12;
        while (offset + 8 <= wavBytes.Length)
        {
            uint chunkId = BinaryPrimitives.ReadUInt32LittleEndian(wavBytes.Slice(offset, 4));
            uint chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(wavBytes.Slice(offset + 4, 4));
            offset += 8;

            if (chunkSize > (uint)(wavBytes.Length - offset))
            {
                throw new InvalidDataException("WAV chunk length exceeds buffer bounds.");
            }

            if (chunkId == FmtTag)
            {
                if (chunkSize < 16)
                {
                    throw new InvalidDataException("WAV fmt chunk is smaller than 16 bytes.");
                }

                ushort audioFormat = BinaryPrimitives.ReadUInt16LittleEndian(wavBytes.Slice(offset, 2));
                ushort numChannels = BinaryPrimitives.ReadUInt16LittleEndian(wavBytes.Slice(offset + 2, 2));
                uint rate = BinaryPrimitives.ReadUInt32LittleEndian(wavBytes.Slice(offset + 4, 4));
                ushort bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(wavBytes.Slice(offset + 14, 2));

                if (audioFormat != 1)
                {
                    throw new NotSupportedException($"Unsupported WAV audio format {audioFormat}. Only uncompressed PCM (1) is supported.");
                }

                if (bitsPerSample != 16)
                {
                    throw new NotSupportedException($"Unsupported WAV bit depth {bitsPerSample}. Only 16-bit PCM is supported.");
                }

                if (numChannels is < 1 or > 2)
                {
                    throw new NotSupportedException($"Unsupported WAV channel count {numChannels}. Only mono (1) and stereo (2) are supported.");
                }

                if (rate == 0)
                {
                    throw new InvalidDataException("WAV sample rate must be greater than zero.");
                }

                channels = numChannels;
                sampleRate = (int)rate;
                foundFmt = true;
            }
            else if (chunkId == DataTag)
            {
                uint frameAlign = foundFmt ? (uint)(channels * 2) : 2u;
                int alignedBytes = (int)(chunkSize - (chunkSize % frameAlign));
                pcmBytes = wavBytes.Slice(offset, alignedBytes).ToArray();
            }

            offset += (int)chunkSize;
            if ((chunkSize & 1u) != 0 && offset < wavBytes.Length)
            {
                offset++;
            }
        }

        if (!foundFmt)
        {
            throw new InvalidDataException("WAV stream is missing a 'fmt ' chunk.");
        }

        if (pcmBytes is null)
        {
            throw new InvalidDataException("WAV stream is missing a 'data' chunk.");
        }

        int blockAlign = channels * 2;
        if (pcmBytes.Length % blockAlign != 0)
        {
            Array.Resize(ref pcmBytes, pcmBytes.Length - (pcmBytes.Length % blockAlign));
        }

        return new Wav16PcmData(sampleRate, channels, pcmBytes);
    }

    /// <summary>
    /// Encodes a valid 16-bit PCM RIFF/WAVE buffer containing zero-amplitude silence.
    /// </summary>
    public static byte[] CreateSilentWav(int sampleRate = 44100, int channels = 1, int sampleFrames = 1024)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        ArgumentOutOfRangeException.ThrowIfLessThan(channels, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channels, 2);
        ArgumentOutOfRangeException.ThrowIfNegative(sampleFrames);

        int dataBytes = sampleFrames * channels * 2;
        var wav = new byte[44 + dataBytes];
        Span<byte> span = wav;

        BinaryPrimitives.WriteUInt32LittleEndian(span[0..4], RiffTag);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..8], (uint)(36 + dataBytes));
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..12], WaveTag);
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..16], FmtTag);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..20], 16u);
        BinaryPrimitives.WriteUInt16LittleEndian(span[20..22], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(span[22..24], (ushort)channels);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..28], (uint)sampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(span[28..32], (uint)(sampleRate * channels * 2));
        BinaryPrimitives.WriteUInt16LittleEndian(span[32..34], (ushort)(channels * 2));
        BinaryPrimitives.WriteUInt16LittleEndian(span[34..36], 16);
        BinaryPrimitives.WriteUInt32LittleEndian(span[36..40], DataTag);
        BinaryPrimitives.WriteUInt32LittleEndian(span[40..44], (uint)dataBytes);
        return wav;
    }
}
