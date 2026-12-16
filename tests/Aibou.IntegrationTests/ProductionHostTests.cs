using System.Buffers;
using Aibou.Compositing;
using Aibou.Core.Hosting;
using Aibou.Core.Time;
using Aibou.Media;
using Aibou.Surfaces;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class ProductionHostTests
{
    [Fact]
    public void PlatePublishesOnlyToSelectedSurfaceInLinearPremultipliedColor()
    {
        FrameRate rate = new(24);
        MediaFormat format = new(MediaStreamKind.Video, "raw", "rawvideo", rate, 1, 1, pixelFormat: "rgba");
        var owner = MemoryPool<byte>.Shared.Rent(4);
        new byte[] { 255, 128, 0, 128 }.CopyTo(owner.Memory.Span);
        using var frame = new MediaBuffer(owner, 4, format, new MediaTimestamp(0, 1, rate));
        var selected = new PixelSurface(new SurfaceId(1), "stage", 1, 1);
        var other = new PixelSurface(new SurfaceId(2), "wings", 2, 1);
        MediaPlate.PresentSrgb(frame, selected);
        Assert.Equal(new byte[] { 128, 28, 0, 128 }, selected.ReadRgba8Pixels().ToArray());
        Assert.True(selected.IsDirty);
        Assert.Throws<ArgumentException>(() => MediaPlate.PresentSrgb(frame, other));
        Assert.False(other.IsDirty);
        Assert.Equal(128, frame.Data.Span[1]);
    }

    [Fact]
    public void ProductionHosts_DisposingPreviewReleasesOnlyItsQueuedFrames()
    {
        FrameRate rate = new(24000, 1001);
        MediaFormat format = new(MediaStreamKind.Video, "raw", "rgba", rate, 1, 1);
        using var live = Start();
        var liveQueue = live.Services.GetRequiredService<BoundedMediaQueue>();
        using var current = Frame(0);
        Assert.True(liveQueue.TryWrite(current));
        for (int i = 0; i < 10; i++)
        {
            using var pending = Frame(i);
            using (var preview = Start())
            {
                var queue = preview.Services.GetRequiredService<BoundedMediaQueue>();
                Assert.True(queue.TryWrite(pending));
                using var rejected = Frame(i + 1);
                Assert.False(queue.TryWrite(rejected));
                Assert.Equal(4, rejected.Data.Length);
                preview.Tick(0);
            }

            Assert.Throws<ObjectDisposedException>(() => pending.Data);
            live.Tick(0);
            Assert.Equal(1, liveQueue.Count);
            Assert.Throws<InvalidOperationException>(() => current.Data);
        }

        liveQueue.Flush();
        Assert.Throws<ObjectDisposedException>(() => current.Data);

        MediaBuffer Frame(long index) =>
            new(MemoryPool<byte>.Shared.Rent(4), 4, format, new MediaTimestamp(index, 1, rate));
    }

    private static IAibouHost Start()
    {
        var host = AibouHostBuilder.Create().AddSingleton(_ => new BoundedMediaQueue(1)).Build();
        host.Start();
        return host;
    }
}
