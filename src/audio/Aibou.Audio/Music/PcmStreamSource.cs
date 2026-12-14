using System.Buffers.Binary;

namespace Aibou.Audio.Music;

/// <summary>
/// Streams 16-bit integer PCM or 32-bit float PCM audio chunks with seeking, optional seamless looping,
/// and zero steady-state allocations during <see cref="ReadInterleavedFloat"/>.
/// </summary>
public sealed class PcmStreamSource : IAudioStreamSource
{
    private const float Int16ToFloatScale = 1.0f / 32768.0f;

    private readonly byte[]? _pcm16Bytes;
    private readonly float[]? _float32Samples;

    /// <inheritdoc />
    public int SampleRate { get; }

    /// <inheritdoc />
    public int Channels { get; }

    /// <inheritdoc />
    public long TotalFrames { get; }

    /// <inheritdoc />
    public long PositionFrames { get; private set; }

    /// <summary>
    /// Gets or sets a value indicating whether reading past the end of the stream wraps seamlessly to frame <c>0</c>.
    /// </summary>
    public bool Loop { get; set; }

    /// <summary>
    /// Initializes a new <see cref="PcmStreamSource"/> backed by decoded 16-bit PCM WAV data.
    /// </summary>
    /// <param name="wavData">Decoded 16-bit PCM WAV payload.</param>
    /// <param name="loop">Whether playback wraps seamlessly at the end of the stream.</param>
    public PcmStreamSource(Wav16PcmData wavData, bool loop = false)
        : this(
            (wavData ?? throw new ArgumentNullException(nameof(wavData))).Pcm16Bytes,
            wavData.SampleRate,
            wavData.Channels,
            loop)
    {
    }

    /// <summary>
    /// Initializes a new <see cref="PcmStreamSource"/> backed by raw little-endian 16-bit signed PCM bytes.
    /// </summary>
    /// <param name="pcm16Bytes">Little-endian 16-bit signed PCM byte array.</param>
    /// <param name="sampleRate">Audio sample rate in Hertz.</param>
    /// <param name="channels">Number of interleaved channels (<c>1</c> or <c>2</c>).</param>
    /// <param name="loop">Whether playback wraps seamlessly at the end of the stream.</param>
    public PcmStreamSource(byte[] pcm16Bytes, int sampleRate, int channels, bool loop = false)
    {
        ArgumentNullException.ThrowIfNull(pcm16Bytes);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(sampleRate, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(channels, 0);

        int bytesPerFrame = channels * sizeof(short);
        if (pcm16Bytes.Length % bytesPerFrame != 0)
        {
            throw new ArgumentException("PCM16 byte length must be a multiple of channels * 2.", nameof(pcm16Bytes));
        }

        _pcm16Bytes = pcm16Bytes;
        SampleRate = sampleRate;
        Channels = channels;
        TotalFrames = pcm16Bytes.Length / bytesPerFrame;
        Loop = loop;
    }

    /// <summary>
    /// Initializes a new <see cref="PcmStreamSource"/> backed by interleaved 32-bit float PCM samples.
    /// </summary>
    /// <param name="interleavedFloat32">Interleaved float32 sample array.</param>
    /// <param name="sampleRate">Audio sample rate in Hertz.</param>
    /// <param name="channels">Number of interleaved channels (<c>1</c> or <c>2</c>).</param>
    /// <param name="loop">Whether playback wraps seamlessly at the end of the stream.</param>
    public PcmStreamSource(float[] interleavedFloat32, int sampleRate, int channels, bool loop = false)
    {
        ArgumentNullException.ThrowIfNull(interleavedFloat32);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(sampleRate, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(channels, 0);

        if (interleavedFloat32.Length % channels != 0)
        {
            throw new ArgumentException("Float32 sample length must be a multiple of channels.", nameof(interleavedFloat32));
        }

        _float32Samples = interleavedFloat32;
        SampleRate = sampleRate;
        Channels = channels;
        TotalFrames = interleavedFloat32.Length / channels;
        Loop = loop;
    }

    /// <inheritdoc />
    public int ReadInterleavedFloat(Span<float> destination)
    {
        int channels = Channels;
        int requestedFrames = destination.Length / channels;
        if (requestedFrames <= 0 || TotalFrames <= 0)
        {
            return 0;
        }

        int framesWritten = 0;
        while (framesWritten < requestedFrames)
        {
            if (PositionFrames >= TotalFrames)
            {
                if (!Loop)
                {
                    break;
                }

                PositionFrames = 0;
            }

            long remainingInSource = TotalFrames - PositionFrames;
            int chunkFrames = (int)Math.Min(requestedFrames - framesWritten, remainingInSource);
            int sampleCount = chunkFrames * channels;
            int dstOffset = framesWritten * channels;

            if (_float32Samples is not null)
            {
                int srcOffset = (int)(PositionFrames * channels);
                _float32Samples.AsSpan(srcOffset, sampleCount).CopyTo(destination.Slice(dstOffset, sampleCount));
            }
            else if (_pcm16Bytes is not null)
            {
                ReadOnlySpan<byte> srcBytes = _pcm16Bytes;
                int byteOffset = (int)(PositionFrames * channels * sizeof(short));
                for (int i = 0; i < sampleCount; i++)
                {
                    short sample = BinaryPrimitives.ReadInt16LittleEndian(srcBytes.Slice(byteOffset + i * sizeof(short), sizeof(short)));
                    destination[dstOffset + i] = sample * Int16ToFloatScale;
                }
            }

            PositionFrames += chunkFrames;
            framesWritten += chunkFrames;
        }

        return framesWritten;
    }

    /// <inheritdoc />
    public void Seek(long frameIndex)
    {
        PositionFrames = Math.Clamp(frameIndex, 0L, TotalFrames);
    }
}
