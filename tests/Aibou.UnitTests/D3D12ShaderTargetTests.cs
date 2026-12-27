using Aibou.RHI;
using Aibou.RHI.D3D12;
using Xunit;

namespace Aibou.UnitTests;

public sealed class D3D12ShaderTargetTests
{
    [Fact]
    public void ShaderTarget_UsesTypedStageProfiles()
    {
        RHIShaderTarget target = RHIShaderTarget.Hlsl6_6;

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
            [RHIDisplayOutputMode.SdrSrgb],
            D3D12RHIDevice.GetOutputModePreference(RHIDisplayOutputMode.SdrSrgb));
        Assert.Equal(
            [RHIDisplayOutputMode.Hdr10Pq, RHIDisplayOutputMode.ScRgb, RHIDisplayOutputMode.SdrSrgb],
            D3D12RHIDevice.GetOutputModePreference(RHIDisplayOutputMode.Hdr10Pq));
        Assert.Equal(
            [RHIDisplayOutputMode.ScRgb, RHIDisplayOutputMode.Hdr10Pq, RHIDisplayOutputMode.SdrSrgb],
            D3D12RHIDevice.GetOutputModePreference(RHIDisplayOutputMode.ScRgb));
    }
}
