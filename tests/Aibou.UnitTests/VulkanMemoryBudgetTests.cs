using Aibou.Core.Memory;
using Aibou.RHI.Vulkan;
using Xunit;

namespace Aibou.UnitTests;

public sealed class VulkanMemoryBudgetTests
{
    [Fact]
    public void SharedAllocationsChargeBackingBlockOnceUntilFinalSliceRetires()
    {
        var budgets = new MemoryBudgetTracker();
        budgets.SetPolicy(MemoryDomain.GpuResident, new MemoryBudgetPolicy(0, 2048));
        var backend = new CountingMemoryBackend();
        var allocator = new VulkanMemoryAllocator(backend, blockBytes: 1024, atomSize: 64, maxBlocks: 4, budgets);

        VulkanMemoryAllocator.Allocation first = allocator.Allocate(64, 16, 0, VulkanMemoryKind.Buffer);
        VulkanMemoryAllocator.Allocation second = allocator.Allocate(128, 16, 0, VulkanMemoryKind.Buffer);
        Assert.Equal(1024, budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes);
        Assert.Equal(1, backend.Allocations);

        first.Dispose();
        Assert.Equal(1024, budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes);
        Assert.Equal(0, backend.Frees);
        second.Dispose();
        Assert.Equal(0, budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes);
        Assert.Equal(1, backend.Frees);

        using (allocator.Allocate(64, 16, 1, VulkanMemoryKind.MappedBuffer))
        {
            Assert.Equal(1024, budgets.GetStats(MemoryDomain.GpuUpload).CurrentBytes);
        }

        Assert.Equal(0, budgets.GetStats(MemoryDomain.GpuUpload).CurrentBytes);
        Assert.Equal(2, backend.Frees);
    }

    [Fact]
    public void HardLimitUsesDedicatedSizedBlockAndFailedBackingAllocationRollsBack()
    {
        var budgets = new MemoryBudgetTracker();
        budgets.SetPolicy(MemoryDomain.GpuResident, new MemoryBudgetPolicy(0, 128));
        var backend = new CountingMemoryBackend();
        var allocator = new VulkanMemoryAllocator(backend, blockBytes: 1024, atomSize: 64, maxBlocks: 4, budgets);

        using (allocator.Allocate(64, 16, 0, VulkanMemoryKind.Buffer))
        {
            Assert.Equal(64, budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes);
        }

        Assert.Equal(0, budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes);
        backend.FailAllocations = true;
        Assert.Throws<InvalidOperationException>(() => allocator.Allocate(64, 16, 0, VulkanMemoryKind.Buffer));
        Assert.Equal(0, budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes);

        backend.FailAllocations = false;
        using (allocator.Allocate(96, 16, 0, VulkanMemoryKind.Image, dedicatedResource: 7))
        {
            Assert.Equal(96, budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes);
        }

        Assert.Equal(0, budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes);
        int allocationsBeforeLimit = backend.Allocations;
        Assert.Throws<InvalidOperationException>(() => allocator.Allocate(256, 16, 0, VulkanMemoryKind.Buffer));
        Assert.Equal(allocationsBeforeLimit, backend.Allocations);
        Assert.Equal(0, budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes);
    }

    private sealed class CountingMemoryBackend : IVulkanMemoryBackend
    {
        internal int Allocations { get; private set; }
        internal int Frees { get; private set; }
        internal bool FailAllocations { get; set; }

        public (ulong Memory, nint Mapped) Allocate(ulong size, uint type, VulkanMemoryKind kind, ulong dedicatedResource)
        {
            if (FailAllocations)
            {
                throw new InvalidOperationException("Injected allocation failure.");
            }

            Allocations++;
            return ((ulong)Allocations, 0);
        }

        public void Free(ulong memory, nint mapped) => Frees++;
    }
}
