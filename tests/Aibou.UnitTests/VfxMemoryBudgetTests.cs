using Aibou.Rhi;
using Aibou.Vfx;
using Xunit;

namespace Aibou.UnitTests;

public sealed class VfxMemoryBudgetTests
{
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
