using Aibou.Compositing;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class CompositingIntegrationTests
{
    [Fact]
    public void NamedPassExportsAreStableAndIndependent()
    {
        LinearRgba[] foreground = [LinearRgba.FromStraight(1, 0, 0, .5f)];
        CompositingLayer[] layers = [new(1, 1, foreground, System.Numerics.Matrix3x2.Identity)];
        CompositingPassGraph graph = new CompositingPassGraph()
            .AddPass("Beauty", 1, 1, layers)
            .AddPass("Matte", 1, 1, []);
        LinearRgba[] output = new LinearRgba[1];

        graph.ExportPass("Beauty", output);
        Assert.Equal(foreground[0], output[0]);
        graph.ExportPass("Matte", output);
        Assert.Equal(LinearRgba.Transparent, output[0]);
        Assert.Equal(new[] { "Beauty", "Matte" }, graph.PassNames);
    }

    [Fact]
    public void RetiredResourcesWaitForFenceAndDisposalWaitsForIdle()
    {
        int disposed = 0;
        int idleWaits = 0;
        using FenceRetirementQueue queue = new(2, () => idleWaits++);
        using ActionOnDispose firstResource = new(() => disposed++);
        queue.Retire(firstResource, 9);

        Assert.Equal(0, queue.Collect(8));
        Assert.Equal(0, disposed);
        Assert.Equal(1, queue.Collect(9));
        Assert.Equal(1, disposed);
        using ActionOnDispose secondResource = new(() => disposed++);
        queue.Retire(secondResource, 10);
        queue.Dispose();

        Assert.Equal(2, disposed);
        Assert.Equal(1, idleWaits);
        Assert.Equal(0, queue.PendingCount);
    }

    [Fact]
    public void RetiredResourcesAreNotDroppedWhenCapacityIsReached()
    {
        using FenceRetirementQueue queue = new(1, static () => { });
        using ActionOnDispose firstResource = new(static () => { });
        queue.Retire(firstResource, 5);
        using ActionOnDispose overflowResource = new(static () => { });

        Assert.Throws<InvalidOperationException>(() => queue.Retire(firstResource, 6));
        Assert.Throws<InvalidOperationException>(() => queue.Retire(overflowResource, 6));
        Assert.Equal(1, queue.Collect(5));
        queue.Dispose();
    }

    private sealed class ActionOnDispose(Action action) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            action();
        }
    }
}
