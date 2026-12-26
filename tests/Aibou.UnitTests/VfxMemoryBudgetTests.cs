using Aibou.Rhi;
using Aibou.Rhi.Vulkan;
using Aibou.Vfx;
using Xunit;

namespace Aibou.UnitTests;

public sealed class VfxMemoryBudgetTests
{
    [Fact]
    public unsafe void VulkanHostVisibleBarDoesNotTurnSeparateMemoryIntoUma()
    {
        VulkanNative.VkPhysicalDeviceMemoryProperties memory = default;
        Assert.Equal(RhiMemoryTopology.Unknown, memory.GetMemoryTopology());
        memory.MemoryHeapCount = memory.MemoryTypeCount = 1;
        memory.MemoryHeapsData[8] = (byte)VulkanNative.MemoryDeviceLocal;
        var types = (VulkanNative.VkMemoryType*)memory.MemoryTypesData;
        types[0].PropertyFlags = VulkanNative.MemoryDeviceLocal | VulkanNative.MemoryHostVisible;
        Assert.Equal(RhiMemoryTopology.Unified, memory.GetMemoryTopology());
        memory.MemoryHeapCount = memory.MemoryTypeCount = 2;
        types[1].HeapIndex = 1;
        types[1].PropertyFlags = VulkanNative.MemoryHostVisible;
        Assert.Equal(RhiMemoryTopology.Discrete, memory.GetMemoryTopology());
    }

    [Fact]
    public void StencilTrafficAndPingPongStorageShareTheParticleBudget()
    {
        var grid = VfxMemoryEstimate.ForGrid(16, 8, 2, readsPerCell: 7);
        var particles = VfxMemoryEstimate.ForParticles(64);
        var budget = new VfxMemoryBudget(12288, 40960);
        using var a = budget.Reserve(grid);
        using var b = budget.Reserve(particles);
        Assert.Equal(12288UL, budget.ResidentBytesInUse);
        budget.RecordDispatch(grid, 1);
        budget.RecordDispatch(particles, 1);
        Assert.Equal(40960UL, budget.BandwidthBytesThisFrame);
        Assert.Throws<InvalidOperationException>(() => budget.RecordDispatch(grid, 1));
        Assert.Throws<OverflowException>(() => VfxMemoryEstimate.ForGrid(int.MaxValue, int.MaxValue, 2));
    }

    [Fact]
    public void ParticleEstimateReportsStorageAndDispatchTraffic()
    {
        VfxMemoryEstimate estimate = VfxMemoryEstimate.ForParticles(17);

        Assert.Equal(64, System.Runtime.InteropServices.Marshal.SizeOf<VfxParticle>());
        Assert.Equal(17 * 64UL, estimate.ResidentBytes);
        Assert.Equal(17 * 64UL, estimate.BytesReadPerDispatch);
        Assert.Equal(17 * 64UL, estimate.BytesWrittenPerDispatch);
        Assert.Equal(17 * 128UL, estimate.DispatchBandwidthBytes);
        Assert.Throws<ArgumentOutOfRangeException>(() => VfxMemoryEstimate.ForParticles(0));
    }

    [Fact]
    public void PlacementUsesReportedTopologyAndKeepsGpuWritableBuffersOnDefaultHeap()
    {
        var unified = new RhiDeviceCapabilities("", 0, false, 0, 0, 0, 0, 0, true, false)
        {
            MemoryTopology = RhiMemoryTopology.Unified
        };
        var unknown = unified with { MemoryTopology = RhiMemoryTopology.Unknown };

        Assert.Equal(RhiHeapType.Upload,
            VfxMemoryEstimate.SelectBufferHeapType(unified, RhiBufferUsage.ShaderResource));
        Assert.Equal(RhiHeapType.Default,
            VfxMemoryEstimate.SelectBufferHeapType(unified, RhiBufferUsage.ShaderResource | RhiBufferUsage.UnorderedAccess));
        Assert.Equal(RhiHeapType.Default,
            VfxMemoryEstimate.SelectBufferHeapType(unified, RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst));
        Assert.Equal(RhiHeapType.Default,
            VfxMemoryEstimate.SelectBufferHeapType(unknown, RhiBufferUsage.ShaderResource));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => VfxMemoryEstimate.SelectBufferHeapType(unified, RhiBufferUsage.None));
    }

    [Fact]
    public void ResidentAndPerFrameBandwidthBudgetsRejectAndRecover()
    {
        VfxMemoryEstimate estimate = VfxMemoryEstimate.ForParticles(8);
        var budget = new VfxMemoryBudget(estimate.ResidentBytes, estimate.DispatchBandwidthBytes);
        using (budget.Reserve(estimate))
        {
            Assert.Equal(estimate.ResidentBytes, budget.ResidentBytesInUse);
            Assert.Throws<InvalidOperationException>(() => budget.Reserve(estimate));

            budget.RecordDispatch(estimate, 10);
            Assert.Equal(estimate.DispatchBandwidthBytes, budget.BandwidthBytesThisFrame);
            Assert.Throws<InvalidOperationException>(() => budget.RecordDispatch(estimate, 10));
            Assert.Equal(estimate.DispatchBandwidthBytes, budget.BandwidthBytesThisFrame);

            budget.RecordDispatch(estimate, 11);
            Assert.Equal(estimate.DispatchBandwidthBytes, budget.BandwidthBytesThisFrame);
            Assert.Throws<InvalidOperationException>(() => budget.RecordDispatch(estimate, 10));
        }

        Assert.Equal(0UL, budget.ResidentBytesInUse);
    }
}
