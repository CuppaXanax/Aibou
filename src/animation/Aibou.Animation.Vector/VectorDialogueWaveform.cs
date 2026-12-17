using System.Buffers.Binary;
using System.Collections.ObjectModel;

namespace Aibou.Animation.Vector;

/// <summary>PCM16 mono 48 kHz dialogue waveform statistics bucketed for visual inspection.</summary>
public sealed class VectorDialogueWaveform
{
    private const int RequiredSampleRate = 48_000;
    private readonly int _sampleRate = RequiredSampleRate;

    private VectorDialogueWaveform(int sampleCount, VectorWaveformBucket[] buckets)
    {
        SampleCount = sampleCount;
        Buckets = new ReadOnlyCollection<VectorWaveformBucket>(buckets);
    }

    /// <summary>Gets the required PCM sample rate.</summary>
    public int SampleRate => _sampleRate;
    /// <summary>Gets the number of decoded mono samples.</summary>
    public int SampleCount { get; }
    /// <summary>Gets the clip duration in seconds.</summary>
    public double DurationSeconds => SampleCount / (double)RequiredSampleRate;
    /// <summary>Gets min, max and RMS amplitude values for each requested timeline bucket.</summary>
    public IReadOnlyList<VectorWaveformBucket> Buckets { get; }

    /// <summary>Decodes a RIFF/WAVE PCM16 mono 48 kHz clip into the requested number of waveform buckets.</summary>
    public static VectorDialogueWaveform Inspect(ReadOnlySpan<byte> wavBytes, int bucketCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bucketCount);
        ReadOnlySpan<byte> pcm = FindPcmData(wavBytes);
        if ((pcm.Length & 1) != 0)
        {
            throw new InvalidDataException("PCM16 audio data must have an even byte length.");
        }

        int sampleCount = pcm.Length / 2;
        VectorWaveformBucket[] buckets = new VectorWaveformBucket[bucketCount];
        for (int bucket = 0; bucket < bucketCount; bucket++)
        {
            int start = (int)((long)bucket * sampleCount / bucketCount);
            int end = (int)((long)(bucket + 1) * sampleCount / bucketCount);
            if (start == end)
            {
                buckets[bucket] = default;
                continue;
            }

            float minimum = 1;
            float maximum = -1;
            double sumSquares = 0;
            for (int sampleIndex = start; sampleIndex < end; sampleIndex++)
            {
                short sample = BinaryPrimitives.ReadInt16LittleEndian(pcm.Slice(sampleIndex * 2, 2));
                float amplitude = sample < 0 ? sample / 32768f : sample / 32767f;
                minimum = Math.Min(minimum, amplitude);
                maximum = Math.Max(maximum, amplitude);
                sumSquares += amplitude * amplitude;
            }

            buckets[bucket] = new VectorWaveformBucket(minimum, maximum, (float)Math.Sqrt(sumSquares / (end - start)));
        }

        return new VectorDialogueWaveform(sampleCount, buckets);
    }

    private static ReadOnlySpan<byte> FindPcmData(ReadOnlySpan<byte> wav)
    {
        if (wav.Length < 12 ||
            BinaryPrimitives.ReadUInt32LittleEndian(wav) != 0x46464952u ||
            BinaryPrimitives.ReadUInt32LittleEndian(wav[8..]) != 0x45564157u)
        {
            throw new InvalidDataException("Expected a RIFF/WAVE file.");
        }

        uint riffSize = BinaryPrimitives.ReadUInt32LittleEndian(wav[4..]);
        if (riffSize < 4 || riffSize > wav.Length - 8)
        {
            throw new InvalidDataException("RIFF size is invalid or truncated.");
        }

        int end = checked((int)riffSize + 8);
        int offset = 12;
        int? sampleRate = null;
        ushort? channels = null;
        ushort? bitsPerSample = null;
        ReadOnlySpan<byte> data = default;
        bool foundData = false;
        while (offset + 8 <= end)
        {
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(wav[(offset + 4)..]);
            int content = offset + 8;
            if (size > end - content)
            {
                throw new InvalidDataException("A WAV chunk exceeds the RIFF boundary.");
            }

            ReadOnlySpan<byte> chunk = wav.Slice(content, (int)size);
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(wav[offset..]);
            if (id == 0x20746D66u)
            {
                if (chunk.Length < 16)
                {
                    throw new InvalidDataException("WAV format chunk is too short.");
                }

                ushort format = BinaryPrimitives.ReadUInt16LittleEndian(chunk);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]);
                sampleRate = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]));
                uint byteRate = BinaryPrimitives.ReadUInt32LittleEndian(chunk[8..]);
                ushort blockAlign = BinaryPrimitives.ReadUInt16LittleEndian(chunk[12..]);
                bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..]);
                if (format != 1 || channels != 1 || sampleRate != RequiredSampleRate ||
                    byteRate != RequiredSampleRate * 2 || blockAlign != 2 || bitsPerSample != 16)
                {
                    throw new NotSupportedException("Dialogue waveform inspection requires PCM16 mono at 48,000 Hz.");
                }
            }
            else if (id == 0x61746164u)
            {
                data = chunk;
                foundData = true;
            }

            offset = checked(content + (int)size + (int)(size & 1));
        }

        if (offset != end)
        {
            throw new InvalidDataException("WAV has a truncated chunk header or invalid padding.");
        }

        if (!foundData)
        {
            throw new InvalidDataException("WAV is missing its data chunk.");
        }

        if (sampleRate is null || channels is null || bitsPerSample is null)
        {
            throw new InvalidDataException("WAV is missing its format chunk.");
        }

        return data;
    }
}
