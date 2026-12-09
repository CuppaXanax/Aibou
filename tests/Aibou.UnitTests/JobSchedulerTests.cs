using Aibou.Core.Jobs;
using Aibou.World;
using Xunit;

namespace Aibou.UnitTests;

public sealed class JobSchedulerTests
{
    [Fact]
    public void JobScheduler_ExecutesAllItemsExactlyOnceWithZeroProcessWideAllocations()
    {
        using var scheduler = new JobScheduler();
        const int count = 65536;
        var results = new int[count];

        JobRangeDelegate work = (start, end, _) =>
        {
            for (int i = start; i < end; i++) results[i] = i + 1;
        };

        // Warmup all worker threads
        for (int w = 0; w < 5; w++)
        {
            scheduler.DispatchParallelFor(count, 4096, work, adaptiveInlineThreshold: 1024);
        }

        // Verify 0 bytes allocated across calling thread + every persistent worker thread
        long totalWorkerAlloc = 0;
        for (int iter = 0; iter < 10; iter++)
        {
            scheduler.DispatchParallelFor(count, 4096, work, adaptiveInlineThreshold: 1024);
            totalWorkerAlloc += scheduler.LastDispatchAllocatedBytes;
        }

        Assert.Equal(0, totalWorkerAlloc);
        for (int i = 0; i < count; i++)
        {
            Assert.Equal(i + 1, results[i]);
        }
    }

    [Fact]
    public void SystemAccessDescriptor_DetectsWriteConflictsAndAllowsDisjointReads()
    {
        var sysA = new SystemAccessDescriptor().Read<int>().Write<float>();
        var sysB = new SystemAccessDescriptor().Read<int>().Write<double>();
        var sysC = new SystemAccessDescriptor().Read<float>();

        Assert.False(sysA.ConflictsWith(sysB)); // Shared read<int> + disjoint writes -> parallel safe
        Assert.True(sysA.ConflictsWith(sysC));  // Write<float> conflicts with Read<float>
    }
}
