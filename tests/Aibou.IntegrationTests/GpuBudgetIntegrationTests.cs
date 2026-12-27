using Aibou.Core.Memory;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class GpuBudgetIntegrationTests
{
    private const int Side = 256;
    private const long Rgba16Bytes = Side * Side * 8;
    private static readonly RHITextureDesc Hdr = new(
        Side, Side, RHIFormat.R16G16B16A16_Float, RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PhysicalTextureReservationRejectsUnderfundedHdrAndRecoversAfterRetirement(bool vulkan)
    {
        if (vulkan && !VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }

        var budgets = new MemoryBudgetTracker();
        using (IRHIDevice device = vulkan
            ? new VulkanRHIDevice(new VulkanRHIOptions
            {
                InitialWidth = 64,
                InitialHeight = 64,
                MemoryBlockBytes = 64 * 1024,
                EnableValidation = true
            }, budgets)
            : new D3D12RHIDevice(new D3D12RHIOptions
            {
                InitialWidth = 64,
                InitialHeight = 64,
                AdapterPreference = RHIAdapterPreference.Software
            }, budgets))
        {
            long Resident() => budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes;
            long baseline = Resident();
            budgets.SetPolicy(MemoryDomain.GpuResident, new MemoryBudgetPolicy(0, baseline + Rgba16Bytes - 1));
            Assert.Throws<InvalidOperationException>(() => device.CreateTexture(Hdr));
            Assert.Equal(baseline, Resident());

            budgets.SetPolicy(MemoryDomain.GpuResident, new MemoryBudgetPolicy(0));
            var texture = device.CreateTexture(Hdr);
            long charged = Resident();
            Assert.True(charged >= baseline + Rgba16Bytes);
            budgets.SetPolicy(MemoryDomain.GpuResident, new MemoryBudgetPolicy(0, charged));
            device.DestroyTexture(texture);
            if (!vulkan)
            {
                Assert.Equal(charged, Resident());
                Assert.Throws<InvalidOperationException>(() => device.CreateTexture(Hdr));
            }

            device.WaitIdle();
            device.BeginFrame();
            Assert.Equal(baseline, Resident());
            var replacement = device.CreateTexture(Hdr);
            Assert.Equal(charged, Resident());
            device.DestroyTexture(replacement);
            device.EndFrame();
        }
        Assert.Equal(0, budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes);
        Assert.Equal(0, budgets.GetStats(MemoryDomain.GpuUpload).CurrentBytes);
    }

    [Fact]
    public void RejectedTlasInstanceUploadReleasesResultAndScratchBuffers()
    {
        var budgets = new MemoryBudgetTracker();
        using var device = new D3D12RHIDevice(new D3D12RHIOptions(), budgets);
        if (!device.Capabilities.SupportsRayTracing)
        {
            return;
        }

        long resident = budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes;
        long upload = budgets.GetStats(MemoryDomain.GpuUpload).CurrentBytes;
        budgets.SetPolicy(MemoryDomain.GpuUpload, new MemoryBudgetPolicy(0, upload));
        var error = Assert.Throws<InvalidOperationException>(() => device.CreateTopLevelAS(1));
        Assert.Contains(nameof(MemoryDomain.GpuUpload), error.Message, StringComparison.Ordinal);
        Assert.Equal(resident, budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes);
        Assert.Equal(upload, budgets.GetStats(MemoryDomain.GpuUpload).CurrentBytes);
        budgets.SetPolicy(MemoryDomain.GpuUpload, new MemoryBudgetPolicy(0));
        device.DestroyAccelerationStructure(device.CreateTopLevelAS(1));
    }

    [Fact]
    public void D3D12FailedBackBufferCreationReleasesEarlierUploadReservations()
    {
        var budgets = new MemoryBudgetTracker();
        budgets.SetPolicy(MemoryDomain.GpuResident, new MemoryBudgetPolicy(0, 1));
        Assert.Throws<InvalidOperationException>(() =>
        {
            using var device = new D3D12RHIDevice(new D3D12RHIOptions
            {
                AdapterPreference = RHIAdapterPreference.Software
            }, budgets);
        });
        Assert.Equal(0, budgets.GetStats(MemoryDomain.GpuResident).CurrentBytes);
        Assert.Equal(0, budgets.GetStats(MemoryDomain.GpuUpload).CurrentBytes);
    }
}
