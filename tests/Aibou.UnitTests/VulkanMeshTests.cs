using Aibou.Rhi.Vulkan;
using Xunit;

namespace Aibou.UnitTests;

public sealed class VulkanMeshTests
{
    [Fact]
    public void MeshDispatchEnforcesPerAxisAndTotalWorkgroupLimitsWithoutOverflow()
    {
        var limits = new VulkanNative.MeshDispatchLimits(128, 64, 32, 8);
        limits.Validate(16, 4, 2);
        Assert.Throws<ArgumentOutOfRangeException>(() => limits.Validate(65, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => limits.Validate(16, 4, 3));
        var large = new VulkanNative.MeshDispatchLimits(uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue);
        Assert.Throws<ArgumentOutOfRangeException>(() => large.Validate(1u << 30, 1u << 30, 16));
    }
}
