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

    [Fact]
    public void DisplayOutputPreference_DoesNotProbeHdrFormatsForSdrRequests()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            throw Xunit.Sdk.SkipException.ForSkip("D3D12 display output negotiation is available only on Windows 10 or later.");
        }

        Assert.Equal(
            [RhiDisplayOutputMode.SdrSrgb],
            D3D12RhiDevice.GetOutputModePreference(RhiDisplayOutputMode.SdrSrgb));
        Assert.Equal(
            [RhiDisplayOutputMode.Hdr10Pq, RhiDisplayOutputMode.ScRgb, RhiDisplayOutputMode.SdrSrgb],
            D3D12RhiDevice.GetOutputModePreference(RhiDisplayOutputMode.Hdr10Pq));
        Assert.Equal(
            [RhiDisplayOutputMode.ScRgb, RhiDisplayOutputMode.Hdr10Pq, RhiDisplayOutputMode.SdrSrgb],
            D3D12RhiDevice.GetOutputModePreference(RhiDisplayOutputMode.ScRgb));
    }
}
