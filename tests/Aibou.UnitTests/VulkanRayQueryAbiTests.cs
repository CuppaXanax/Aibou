using Aibou.Rhi.Vulkan;
using Xunit;

namespace Aibou.UnitTests;

public sealed class VulkanRayQueryAbiTests
{
    [Fact]
    public void SpaceNineMapsToTheFixedAccelerationStructureBinding()
    {
        Assert.Equal(VulkanBindingAbi.BindlessSampledImageSet, VulkanBindingAbi.GetDescriptorSet(9));
        Assert.Equal(3u, VulkanBindingAbi.BindlessAccelerationStructureBinding);
        Assert.Equal(16u, VulkanBindingAbi.RayTracingDescriptorCount);
        Assert.Equal(3, VulkanBindingAbi.Version);
    }

    [Fact]
    public void RegisterSpacesAboveRayTracingRangeAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => VulkanBindingAbi.GetDescriptorSet(10));
    }
}
