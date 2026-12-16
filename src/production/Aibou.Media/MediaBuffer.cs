using System.Buffers;

namespace Aibou.Media;

/// <summary>An owned timed media payload. Dispose it once after the final consumer completes.</summary>
public sealed class MediaBuffer : IDisposable
{
    private IMemoryOwner<byte>? _owner;

    /// <summary>Creates a timed media buffer that owns <paramref name="owner"/> on success.</summary>
    /// <param name="owner">The memory owner transferred into this buffer.</param>
    /// <param name="length">The number of valid bytes in the owned memory.</param>
    /// <param name="format">The stream format.</param>
    /// <param name="timestamp">The presentation time and duration.</param>
    /// <param name="streamId">Stable stream identifier.</param>
    /// <param name="sourceOrdinal">Source order for equal timestamps.</param>
    /// <param name="sampleFrames">Audio sample frames represented, or zero for video.</param>
    public MediaBuffer(
        IMemoryOwner<byte> owner,
        int length,
        MediaFormat format,
        MediaTimestamp timestamp,
        int streamId = 0,
        long sourceOrdinal = 0,
        int sampleFrames = 0)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(format);
        if (length < 0 || length > owner.Memory.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }

        if (sampleFrames < 0 || (format.Kind == MediaStreamKind.Video && sampleFrames != 0))
        {
            throw new ArgumentOutOfRangeException(nameof(sampleFrames));
        }

        if (format.Kind == MediaStreamKind.Audio && format.SampleRate > 0 && sampleFrames == 0)
        {
            throw new ArgumentException("Audio buffers must state their sample-frame count.", nameof(sampleFrames));
        }

        _owner = owner;
        OwnedBytes = owner.Memory.Length;
        Length = length;
        Format = format;
        Timestamp = timestamp;
        StreamId = streamId;
        SourceOrdinal = sourceOrdinal;
        SampleFrames = sampleFrames;
    }

    /// <summary>Gets the valid bytes. Access after disposal throws.</summary>
    public ReadOnlyMemory<byte> Data => (_owner ?? throw new ObjectDisposedException(nameof(MediaBuffer))).Memory[..Length];

    /// <summary>Gets valid payload length.</summary>
    public int Length { get; }

    /// <summary>Gets the owned memory region capacity used for queue byte limits.</summary>
    public int OwnedBytes { get; }

    /// <summary>Gets the media format.</summary>
    public MediaFormat Format { get; }

    /// <summary>Gets presentation timing.</summary>
    public MediaTimestamp Timestamp { get; }

    /// <summary>Gets stable stream identity.</summary>
    public int StreamId { get; }

    /// <summary>Gets source ordinal for deterministic timestamp ties.</summary>
    public long SourceOrdinal { get; }

    /// <summary>Gets audio sample frames, not interleaved scalar samples; zero for video.</summary>
    public int SampleFrames { get; }

    /// <summary>Releases the owned payload.</summary>
    public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Dispose();
}
