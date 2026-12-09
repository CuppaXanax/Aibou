using System.Numerics;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Core.Memory;
using Xunit;

namespace Aibou.UnitTests;

public sealed class CoreTests
{
    [Fact]
    public void LinearArena_AllocatesResetsAndTracksBudget()
    {
        var tracker = new MemoryBudgetTracker();
        using (var arena = new LinearArena(64 * 1024, 64, tracker))
        {
            var span = arena.Allocate<Matrix4x4>(16, zeroInit: true);
            Assert.Equal(16, span.Length);
            Assert.True(arena.UsedBytes >= 16 * 64);

            arena.Reset();
            Assert.Equal((nuint)0, arena.UsedBytes);
            Assert.True(arena.HighWaterMarkBytes >= 16 * 64);

            Assert.Throws<OutOfMemoryException>(() => arena.Allocate<Matrix4x4>(2000));
        }
        Assert.Equal(0, tracker.GetStats(MemoryDomain.UnmanagedArena).CurrentBytes);
    }

    [Fact]
    public void UnmanagedPool_RejectsStaleHandlesAndEnforcesCapacity()
    {
        using var pool = new UnmanagedPool<Vector4>(2);
        var h1 = pool.Allocate(new Vector4(1, 2, 3, 4));
        var h2 = pool.Allocate(new Vector4(5, 6, 7, 8));
        Assert.Throws<InvalidOperationException>(() => pool.Allocate());

        Assert.True(pool.Free(h1));
        Assert.False(pool.IsValid(h1));
        Assert.Throws<InvalidOperationException>(() => pool.GetRef(h1));

        var h3 = pool.Allocate(new Vector4(9, 10, 11, 12));
        Assert.Equal(h1.Index, h3.Index);
        Assert.NotEqual(h1.Generation, h3.Generation);
        Assert.True(pool.IsValid(h3));
        Assert.True(pool.IsValid(h2));
    }

    [Fact]
    public void FixedRingQueue_EnforcesPowerOfTwoAndFifoOrder()
    {
        Assert.Throws<ArgumentException>(() => new FixedRingQueue<int>(3));
        var q = new FixedRingQueue<int>(4);
        Assert.True(q.TryEnqueue(10));
        Assert.True(q.TryEnqueue(20));
        Assert.True(q.TryEnqueue(30));
        Assert.True(q.TryEnqueue(40));
        Assert.False(q.TryEnqueue(50));

        Assert.True(q.TryDequeue(out int a) && a == 10);
        Assert.True(q.TryDequeue(out int b) && b == 20);
        Assert.True(q.TryEnqueue(50));
        Assert.Equal(3, q.Count);
        q.Clear();
        Assert.Equal(0, q.Count);
    }

    [Fact]
    public void MemoryBudgetTracker_EnforcesHardReserveAndTracksPeak()
    {
        var tracker = new MemoryBudgetTracker();
        tracker.SetBudget(MemoryDomain.AssetCache, 1000);
        Assert.True(tracker.TryReserve(MemoryDomain.AssetCache, 600, allowOverBudget: false));
        Assert.False(tracker.TryReserve(MemoryDomain.AssetCache, 500, allowOverBudget: false));
        Assert.Equal(600, tracker.GetStats(MemoryDomain.AssetCache).CurrentBytes);
        tracker.RecordRelease(MemoryDomain.AssetCache, 600);
        Assert.Equal(0, tracker.GetStats(MemoryDomain.AssetCache).CurrentBytes);
        Assert.Equal(600, tracker.GetStats(MemoryDomain.AssetCache).PeakBytes);
    }

    [Fact]
    public void SpatialTypes_TransformAndBoundsOperateCorrectly()
    {
        var box = BoundingBox.Empty;
        box.Encapsulate(new Vector3(-1, -2, -3));
        box.Encapsulate(new Vector3(1, 2, 3));
        Assert.Equal(Vector3.Zero, box.Center);
        Assert.Equal(new Vector3(1, 2, 3), box.Extents);

        var sphere = box.ToBoundingSphere().Transform(Matrix4x4.CreateScale(2f) * Matrix4x4.CreateTranslation(5, 0, 0));
        Assert.Equal(new Vector3(5, 0, 0), sphere.Center);
        Assert.True(sphere.Radius > 7.0f);
    }

    [Fact]
    public void FrameProfiler_ComputesPercentilesAndMiddlewareRecordsFrames()
    {
        var profiler = new FrameProfiler(64);
        using var host = AibouHostBuilder.Create()
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.RunFrames(25);
        var summary = profiler.ComputeSummary(warmupFramesToSkip: 5);
        Assert.Equal(20, summary.SampleCount);
        Assert.True(summary.P99FrameMs >= summary.P50FrameMs);
    }
}
