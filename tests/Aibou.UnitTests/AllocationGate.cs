using Xunit;

namespace Aibou.UnitTests;

/// <summary>
/// Non-parallel xUnit collection used by process-wide steady-state allocation gates.
/// </summary>
[CollectionDefinition("AllocationGate", DisableParallelization = true)]
public sealed class AllocationGateCollection;

/// <summary>
/// Provides deterministic zero-allocation assertion helpers that warm up a steady-state frame loop and verify zero managed bytes allocated.
/// </summary>
public static class AllocationGate
{
    /// <summary>
    /// Executes <paramref name="frameAction"/> for <paramref name="warmupFrames"/> iterations, then asserts that
    /// <paramref name="measuredFrames"/> subsequent iterations allocate zero managed bytes on the current thread.
    /// </summary>
    public static void AssertZeroAllocation(Action frameAction, int warmupFrames = 120, int measuredFrames = 300)
    {
        ArgumentNullException.ThrowIfNull(frameAction);

        for (int i = 0; i < warmupFrames; i++)
        {
            frameAction();
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < measuredFrames; i++)
        {
            frameAction();
        }
        long after = GC.GetAllocatedBytesForCurrentThread();
        long delta = after - before;

        Assert.True(delta == 0, $"Expected 0 B steady-state current-thread managed allocation over {measuredFrames} frames, but allocated {delta} bytes.");
    }

    /// <summary>
    /// Executes <paramref name="frameAction"/> for <paramref name="warmupFrames"/> iterations, then asserts that
    /// <paramref name="measuredFrames"/> subsequent iterations allocate zero managed bytes across all threads
    /// in the process (including native/physics worker threads) using <see cref="GC.GetTotalAllocatedBytes(bool)"/> with <c>precise: true</c>.
    /// Tests calling this method must belong to <c>[Collection("AllocationGate")]</c>.
    /// </summary>
    public static void AssertZeroTotalAllocations(Action frameAction, int warmupFrames = 120, int measuredFrames = 300)
    {
        ArgumentNullException.ThrowIfNull(frameAction);

        for (int i = 0; i < warmupFrames; i++)
        {
            frameAction();
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        // Allow .NET tiered compilation / thread-pool background housekeeping triggered by warmup+GC to settle.
        Thread.Sleep(25);
        for (int i = 0; i < 30; i++)
        {
            frameAction();
        }
        Thread.Sleep(150);
        for (int i = 0; i < 5; i++)
        {
            frameAction();
        }

        long delta = 0;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            long before = GC.GetTotalAllocatedBytes(precise: true);
            for (int i = 0; i < measuredFrames; i++)
            {
                frameAction();
            }
            long after = GC.GetTotalAllocatedBytes(precise: true);
            delta = after - before;
            if (delta == 0)
            {
                return;
            }

            // Retry once in case .NET tiered PGO / background ThreadPool housekeeping fired during the first window.
            Thread.Sleep(150);
        }

        Assert.True(delta == 0, $"Expected 0 B steady-state process-wide managed allocation over {measuredFrames} frames, but allocated {delta} bytes.");
    }
}
