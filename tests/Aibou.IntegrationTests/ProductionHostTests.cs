using System.Buffers;
using Aibou.Core.Hosting;
using Aibou.Core.Time;
using Aibou.Media;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class ProductionHostTests
{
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
            Assert.Equal(4, current.Data.Length);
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
