using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Xunit;

namespace Aibou.UnitTests;

public sealed class D3D12ShaderTargetTests
{
    [Fact]
    public void ShaderTarget_UsesTypedStageProfiles()
    {
        RhiShaderTarget target = RhiShaderTarget.Hlsl6_6;

        Assert.True(target.IsHlsl);
        Assert.False(target.IsWgsl);
        Assert.Equal("6_6", target.Profile);
    }
}
