using System.Numerics;
using Aibou.Core.Math;
using Aibou.Rendering.Outdoors;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class OutdoorTileStreamTests
{
    [Fact]
    public void Update_LoadsCenteredSquareAndDisposesDepartures()
    {
        var loads = new List<(long X, long Z)>();
        var disposed = new List<(long X, long Z)>();
        using var stream = new OutdoorTileStream(10f, 1, (x, z, _) =>
        {
            loads.Add((x, z));
            return new CallbackDisposable(() => disposed.Add((x, z)));
        });

        stream.Update(Vector3.Zero, WorldOrigin.Zero);

        Assert.Equal(9, stream.ResidentCount);
        Assert.Equal(9, loads.Count);
        Assert.Contains((-1L, -1L), loads);
        Assert.Contains((1L, 1L), loads);

        stream.Update(new Vector3(10f, 0f, 0f), WorldOrigin.Zero);

        Assert.Equal(9, stream.ResidentCount);
        Assert.Equal(12, loads.Count);
        Assert.Equal(3, disposed.Count);
        Assert.All(disposed, tile => Assert.Equal(-1L, tile.X));
    }

    [Fact]
    public void Update_UsesSignedLargeGlobalTileIndicesAndLocalTranslation()
    {
        long loadedX = 0;
        long loadedZ = 0;
        Vector3 loadedTranslation = default;
        var origin = new WorldOrigin(9_007_199_254_740_992d, 120.5d, -9_007_199_254_740_992d);
        using var stream = new OutdoorTileStream(1f, 0, (x, z, translation) =>
        {
            loadedX = x;
            loadedZ = z;
            loadedTranslation = translation;
            return new CallbackDisposable(static () => { });
        });

        stream.Update(new Vector3(-1f, 0f, 1f), origin);

        Assert.Equal(9_007_199_254_740_991L, loadedX);
        Assert.Equal(-9_007_199_254_740_991L, loadedZ);
        Assert.Equal(new Vector3(-1f, -120.5f, 1f), loadedTranslation);
    }

    [Fact]
    public void Update_RebaseWithSameGlobalCameraDoesNotReloadTiles()
    {
        int loadCount = 0;
        int disposeCount = 0;
        using var stream = new OutdoorTileStream(8f, 1, (_, _, _) =>
        {
            loadCount++;
            return new CallbackDisposable(() => disposeCount++);
        });

        stream.Update(new Vector3(5f, 0f, -3f), WorldOrigin.Zero);
        stream.Update(new Vector3(-995f, 0f, 497f), new WorldOrigin(1_000d, 200d, -500d));

        Assert.Equal(9, stream.ResidentCount);
        Assert.Equal(9, loadCount);
        Assert.Equal(0, disposeCount);
    }

    [Fact]
    public void Update_RetriesTilesWhoseLoadCallbackFails()
    {
        int attempts = 0;
        using var stream = new OutdoorTileStream(4f, 0, (_, _, _) =>
        {
            attempts++;
            if (attempts == 1)
            {
                throw new InvalidOperationException("Temporary load failure.");
            }
            return new CallbackDisposable(static () => { });
        });

        Assert.Throws<InvalidOperationException>(() => stream.Update(Vector3.Zero, WorldOrigin.Zero));
        Assert.Equal(0, stream.ResidentCount);

        stream.Update(Vector3.Zero, WorldOrigin.Zero);

        Assert.Equal(2, attempts);
        Assert.Equal(1, stream.ResidentCount);
    }

    [Fact]
    public void Update_SteadyStateDoesNotAllocate()
    {
        using var stream = new OutdoorTileStream(16f, 2, static (_, _, _) => new CallbackDisposable(static () => { }));
        stream.Update(Vector3.Zero, WorldOrigin.Zero);
        stream.Update(Vector3.Zero, WorldOrigin.Zero);

        long before = GC.GetAllocatedBytesForCurrentThread();
        stream.Update(Vector3.Zero, WorldOrigin.Zero);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
    }

    private sealed class CallbackDisposable(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}
