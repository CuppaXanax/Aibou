using System.Numerics;
using Aibou.Rendering;
using Xunit;

namespace Aibou.UnitTests;

public sealed class LightLinkTests
{
    [Fact]
    public void SetLightLinkMask_UpdatesOnlyTheResolvedInstance()
    {
        var scene = new RenderScene(maxInstances: 2);
        uint first = scene.AddInstance(default, default, Matrix4x4.Identity);
        uint second = scene.AddInstance(default, default, Matrix4x4.Identity);

        Assert.True(scene.SetLightLinkMask(first, 0x0005));
        Assert.True(scene.TryGetInstance(first, out RenderInstance firstInstance));
        Assert.True(scene.TryGetInstance(second, out RenderInstance secondInstance));
        Assert.Equal((ushort)0x0005, firstInstance.LightLinkMask);
        Assert.Equal((ushort)0, secondInstance.LightLinkMask);

        Assert.True(scene.RemoveInstance(first));
        Assert.False(scene.SetLightLinkMask(first, 0x0003));
    }
}
