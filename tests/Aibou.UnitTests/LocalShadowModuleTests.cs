using Aibou.Rendering.Shaders.Modules.Lighting;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class LocalShadowModuleTests
{
    [Theory]
    [InlineData(-1f, 0f, 0f, 0)]
    [InlineData(1f, 0f, 0f, 1)]
    [InlineData(0f, -1f, 0f, 2)]
    [InlineData(0f, 1f, 0f, 3)]
    [InlineData(0f, 0f, -1f, 4)]
    [InlineData(0f, 0f, 1f, 5)]
    [InlineData(-1f, 1f, -1f, 0)]
    [InlineData(0f, 1f, 1f, 3)]
    [InlineData(0f, 0f, 0f, -1)]
    public void SelectLocalPointShadowFace_UsesLightToSurfaceDirection(
        float lX,
        float lY,
        float lZ,
        int expectedFace)
    {
        Assert.Equal(
            expectedFace,
            LocalShadowModule.SelectLocalPointShadowFace(new Float3(lX, lY, lZ)));
    }

    [Fact]
    public void ContactRefinement_ChangesVisibilityForBoundedNearBlocker()
    {
        float regular = LocalShadowModule.CompareLocalShadowContactDepth(
            linearSample: 9.99f,
            linearRef: 10.0f,
            regularBias: 0.02f,
            baseBias: 0.001f,
            texelWorld: 0.01f,
            nDotL: 1.0f,
            contactRange: 0.25f,
            contactRefinement: false);
        float refined = LocalShadowModule.CompareLocalShadowContactDepth(
            linearSample: 9.99f,
            linearRef: 10.0f,
            regularBias: 0.02f,
            baseBias: 0.001f,
            texelWorld: 0.01f,
            nDotL: 1.0f,
            contactRange: 0.25f,
            contactRefinement: true);

        Assert.Equal(1.0f, regular);
        Assert.Equal(0.0f, refined);
    }

    [Fact]
    public void ContactRefinement_LeavesFarBlockersAndDisabledModeUnchanged()
    {
        const float regularBias = 0.02f;
        float farGapBias = LocalShadowModule.ComputeLocalShadowContactBias(
            regularBias,
            baseBias: 0.001f,
            texelWorld: 0.01f,
            nDotL: 1.0f,
            blockerGap: 0.5f,
            contactRange: 0.25f);
        float disabled = LocalShadowModule.CompareLocalShadowContactDepth(
            linearSample: 9.99f,
            linearRef: 10.0f,
            regularBias: regularBias,
            baseBias: 0.001f,
            texelWorld: 0.01f,
            nDotL: 1.0f,
            contactRange: 0.25f,
            contactRefinement: false);

        Assert.Equal(regularBias, farGapBias);
        Assert.Equal(1.0f, disabled);
    }

    [Fact]
    public void ContactRefinement_UsesSingleCenterAtZeroSoftnessAndCapsTightKernel()
    {
        Assert.Equal(0.0f, LocalShadowModule.ComputeLocalShadowContactFilterRadius(0.0f));
        Assert.Equal(0.25f, LocalShadowModule.ComputeLocalShadowContactFilterRadius(0.25f));
        Assert.Equal(0.5f, LocalShadowModule.ComputeLocalShadowContactFilterRadius(4.0f));
    }
}
