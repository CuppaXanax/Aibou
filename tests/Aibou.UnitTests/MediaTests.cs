using System.Buffers;
using Aibou.Core.Time;
using Aibou.Media;
using Aibou.Plugin.FFmpeg;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class MediaTests
{
    [Fact]
    public void NegotiationRespectsDeclaredColorAndRejectsMissingTimingBeforeTransfer()
    {
        var rate = new FrameRate(24);
        var requested = new MediaFormat(MediaStreamKind.Video, "raw", "rgba", rate,
            colorSpace: "bt709", colorRange: "full", transferFunction: "srgb", alphaMode: "straight");
        var other = new MediaFormat(MediaStreamKind.Video, "raw", "rgba", rate,
            colorSpace: "bt709", colorRange: "full", transferFunction: "linear", alphaMode: "straight");
        Assert.Same(requested, MediaFormatNegotiator.Negotiate(requested, [other, requested]));
        using var owner = new TrackingOwner(4);
        Assert.Throws<ArgumentException>(() => new MediaBuffer(owner, 4, requested, default));
        Assert.False(owner.IsDisposed);
    }

    [Fact]
    public void TimestampConvertsAbsoluteBoundariesWithFloorForNegativePts()
    {
        var timestamp = new MediaTimestamp(-1, 2, new FrameRate(3));

        Assert.Equal(-1, timestamp.ConvertPresentationFloor(new FrameRate(2)));
        Assert.Equal(0, timestamp.ConvertEndFloor(new FrameRate(2)));
        Assert.Equal(1, timestamp.ConvertDurationFloor(new FrameRate(2)));
    }

    [Fact]
    public void AudioMetadataUsesSampleFramesAndQueueTransfersOwnershipOnlyOnSuccess()
    {
        var format = new MediaFormat(MediaStreamKind.Audio, "wav", "pcm_s16le", new FrameRate(48_000), sampleRate: 48_000, channels: 2);
        using var firstOwner = new TrackingOwner(16);
        using var first = new MediaBuffer(firstOwner, 16, format, new MediaTimestamp(0, 4, new FrameRate(48_000)), sampleFrames: 4);
        using var queue = new BoundedMediaQueue(1);
        Assert.True(queue.TryWrite(first));

        using var secondOwner = new TrackingOwner(16);
        using var second = new MediaBuffer(secondOwner, 16, format, new MediaTimestamp(4, 4, new FrameRate(48_000)), sampleFrames: 4);
        Assert.False(queue.TryWrite(second));
        Assert.False(secondOwner.IsDisposed);
        second.Dispose();
        Assert.True(secondOwner.IsDisposed);

        Assert.True(queue.TryRead(out MediaBuffer? read));
        Assert.Same(first, read);
        read!.Dispose();
        Assert.True(firstOwner.IsDisposed);
        Assert.Equal(0, queue.Count);
        Assert.Equal(0, queue.QueuedBytes);

        using var byteLimited = new BoundedMediaQueue(2, maximumBytes: 8);
        using var oversizedOwner = new TrackingOwner(16);
        using var oversized = new MediaBuffer(oversizedOwner, 4, format, new MediaTimestamp(8, 4, new FrameRate(48_000)), sampleFrames: 4);
        Assert.False(byteLimited.TryWrite(oversized));
        Assert.False(oversizedOwner.IsDisposed);
    }

    [Fact]
    public void FlushReleasesQueuedBuffersAndFormatNegotiationRejectsUnsupportedCodecs()
    {
        var requested = new MediaFormat(MediaStreamKind.Video, "mp4", "h264", new FrameRate(1, 90_000), width: 1920, height: 1080);
        var supported = new MediaFormat(MediaStreamKind.Video, "mp4", "h264", new FrameRate(1, 90_000), width: 1920, height: 1080);
        Assert.Same(supported, MediaFormatNegotiator.Negotiate(requested, [supported]));
        Assert.Throws<NotSupportedException>(() =>
            MediaFormatNegotiator.Negotiate(requested, [new MediaFormat(MediaStreamKind.Video, "mp4", "hevc", new FrameRate(1, 90_000))]));

        using var owner = new TrackingOwner(8);
        using var buffer = new MediaBuffer(owner, 8, supported, new MediaTimestamp(0, 1, new FrameRate(24)));
        using var queue = new BoundedMediaQueue(1);
        Assert.True(queue.TryWrite(buffer));
        queue.Flush();
        Assert.True(owner.IsDisposed);
    }

    [Fact]
    public void QueueRejectsDisposedAndDuplicateOwnersWithoutReleasingQueuedPayloads()
    {
        var format = new MediaFormat(MediaStreamKind.Video, "raw", "rgb24", new FrameRate(24), width: 1, height: 1);
        using var queue = new BoundedMediaQueue(2);
        using var owner = new TrackingOwner(3);
        using var buffer = new MediaBuffer(owner, 3, format, new MediaTimestamp(0, 1, new FrameRate(24)));
        Assert.True(queue.TryWrite(buffer));
        Assert.Throws<InvalidOperationException>(() => queue.TryWrite(buffer));
        Assert.Throws<InvalidOperationException>(() => _ = buffer.Data);
        buffer.Dispose();
        Assert.False(owner.IsDisposed);
        Assert.True(queue.TryRead(out MediaBuffer? read));
        Assert.Same(buffer, read);
        Assert.Equal(3, read!.Data.Length);
        read.Dispose();
        Assert.True(owner.IsDisposed);

        using var disposedOwner = new TrackingOwner(3);
        using var disposed = new MediaBuffer(disposedOwner, 3, format, new MediaTimestamp(1, 1, new FrameRate(24)));
        disposed.Dispose();
        Assert.Throws<ObjectDisposedException>(() => queue.TryWrite(disposed));
    }

    [Fact]
    public void BorrowedPayloadReadHasNoSteadyStateAllocation()
    {
        var format = new MediaFormat(MediaStreamKind.Video, "raw", "rgb24", new FrameRate(24), width: 1, height: 1);
        using var owner = new TrackingOwner(3);
        using var buffer = new MediaBuffer(owner, 3, format, new MediaTimestamp(0, 1, new FrameRate(24)));
        AllocationGate.AssertZeroAllocation(() => _ = buffer.Data.Span[0], warmupFrames: 20, measuredFrames: 100);
    }

    [Fact]
    public void FfmpegProcessBackendExplicitlyReportsBrowserLimitation()
    {
        Assert.Equal(!OperatingSystem.IsBrowser(), FfmpegMediaBackend.IsSupported);
    }

    private sealed class TrackingOwner : IMemoryOwner<byte>
    {
        private readonly byte[] _data;

        public TrackingOwner(int length) => _data = new byte[length];

        public bool IsDisposed { get; private set; }

        public Memory<byte> Memory => IsDisposed ? throw new ObjectDisposedException(nameof(TrackingOwner)) : _data;

        public void Dispose() => IsDisposed = true;
    }
}
