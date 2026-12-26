using Aibou.Rhi.Vulkan;
using Xunit;

namespace Aibou.UnitTests;

public sealed class VulkanReadbackLifetimeTests
{
    [Fact]
    public void FailedSubmitKeepsPoolAndStagingAliveUntilIdle()
    {
        var lifetime = new VulkanReadbackLifetime();
        var released = new List<string>();
        lifetime.Begin();
        Assert.True(lifetime.TryDefer(() => released.Add("pool")));
        Assert.True(lifetime.TryDefer(() => released.Add("staging")));
        Assert.Throws<InvalidOperationException>(lifetime.Begin);
        Assert.Empty(released);

        lifetime.Retire();
        lifetime.Begin();
        lifetime.Retire();
        Assert.Equal(["pool", "staging"], released);
        Assert.False(lifetime.TryDefer(() => released.Add("unrelated")));
    }
}
