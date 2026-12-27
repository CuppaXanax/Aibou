using Aibou.RHI;
using Aibou.RHI.Vulkan;
using Aibou.VFX;
using Xunit;

namespace Aibou.UnitTests;

public sealed class VFXMemoryBudgetTests
{
    [Fact]
    public unsafe void VulkanHostVisibleBarDoesNotTurnSeparateMemoryIntoUma()
    {
        VulkanNative.VkPhysicalDeviceMemoryProperties memory = default;
        Assert.Equal(RHIMemoryTopology.Unknown, memory.GetMemoryTopology());
        memory.MemoryHeapCount = memory.MemoryTypeCount = 1;
        memory.MemoryHeapsData[8] = (byte)VulkanNative.MemoryDeviceLocal;
        var types = (VulkanNative.VkMemoryType*)memory.MemoryTypesData;
        types[0].PropertyFlags = VulkanNative.MemoryDeviceLocal | VulkanNative.MemoryHostVisible;
        Assert.Equal(RHIMemoryTopology.Unified, memory.GetMemoryTopology());
        memory.MemoryHeapCount = memory.MemoryTypeCount = 2;
        types[1].HeapIndex = 1;
        types[1].PropertyFlags = VulkanNative.MemoryHostVisible;
        Assert.Equal(RHIMemoryTopology.Discrete, memory.GetMemoryTopology());
    }

    [Fact]
    public void StencilTrafficAndPingPongStorageShareTheParticleBudget()
    {
        var grid = VFXMemoryEstimate.ForGrid(16, 8, 2, readsPerCell: 7);
        var particles = VFXMemoryEstimate.ForParticles(64);
        var budget = new VFXMemoryBudget(12288, 40960);
        using var a = budget.Reserve(grid);
        using var b = budget.Reserve(particles);
        Assert.Equal(12288UL, budget.ResidentBytesInUse);
        budget.RecordDispatch(grid, 1);
        budget.RecordDispatch(particles, 1);
        Assert.Equal(40960UL, budget.BandwidthBytesThisFrame);
        Assert.Throws<InvalidOperationException>(() => budget.RecordDispatch(grid, 1));
        Assert.Throws<OverflowException>(() => VFXMemoryEstimate.ForGrid(int.MaxValue, int.MaxValue, 2));
    }

    [Fact]
    public void ParticleEstimateReportsStorageAndDispatchTraffic()
    {
        VFXMemoryEstimate estimate = VFXMemoryEstimate.ForParticles(17);

        Assert.Equal(64, System.Runtime.InteropServices.Marshal.SizeOf<VFXParticle>());
        Assert.Equal(17 * 64UL, estimate.ResidentBytes);
        Assert.Equal(17 * 64UL, estimate.BytesReadPerDispatch);
        Assert.Equal(17 * 64UL, estimate.BytesWrittenPerDispatch);
        Assert.Equal(17 * 128UL, estimate.DispatchBandwidthBytes);
        Assert.Throws<ArgumentOutOfRangeException>(() => VFXMemoryEstimate.ForParticles(0));
    }

    [Fact]
    public void PlacementUsesReportedTopologyAndKeepsGpuWritableBuffersOnDefaultHeap()
    {
        var unified = new RHIDeviceCapabilities("", 0, false, 0, 0, 0, 0, 0, true, false)
        {
            MemoryTopology = RHIMemoryTopology.Unified
        };
        var unknown = unified with { MemoryTopology = RHIMemoryTopology.Unknown };

        Assert.Equal(RHIHeapType.Upload,
            VFXMemoryEstimate.SelectBufferHeapType(unified, RHIBufferUsage.ShaderResource));
        Assert.Equal(RHIHeapType.Default,
            VFXMemoryEstimate.SelectBufferHeapType(unified, RHIBufferUsage.ShaderResource | RHIBufferUsage.UnorderedAccess));
        Assert.Equal(RHIHeapType.Default,
            VFXMemoryEstimate.SelectBufferHeapType(unified, RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst));
        Assert.Equal(RHIHeapType.Default,
            VFXMemoryEstimate.SelectBufferHeapType(unknown, RHIBufferUsage.ShaderResource));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => VFXMemoryEstimate.SelectBufferHeapType(unified, RHIBufferUsage.None));
    }

    [Fact]
    public void ResidentAndPerFrameBandwidthBudgetsRejectAndRecover()
    {
        VFXMemoryEstimate estimate = VFXMemoryEstimate.ForParticles(8);
        var budget = new VFXMemoryBudget(estimate.ResidentBytes, estimate.DispatchBandwidthBytes);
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
