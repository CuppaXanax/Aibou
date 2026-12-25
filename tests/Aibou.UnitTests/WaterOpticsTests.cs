using Aibou.Rendering.Shaders.Modules.Lighting;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class WaterOpticsTests
{
    [Fact]
    public void WaterNormal_PreservesWavePhaseAcrossRenderingOriginShifts()
    {
        const double originX = 12_345_678.25;
        const double originZ = -9_876_543.5;
        const float shiftX = 384.25f;
        const float shiftZ = -129.5f;
        Float2 oldPhase = WaterOpticsPhase.FromGlobalAnchor(originX, originZ);
        Float2 shiftedPhase = WaterOpticsPhase.FromGlobalAnchor(originX + shiftX, originZ + shiftZ);
        Float3 before = WaterOptics.WaterNormal(new Float2(71.25f, -18.75f), oldPhase, 3.5f, 1.2f);
        Float3 after = WaterOptics.WaterNormal(
            new Float2(71.25f - shiftX, -18.75f - shiftZ), shiftedPhase, 3.5f, 1.2f);

        AssertClose(before, after, 2e-5f);
    }

    [Fact]
    public void WaterResponse_IncreasesReflectionAtGrazingAngles()
    {
        Float3 normal = new(0f, 1f, 0f);
        Float3 sun = new(0f, 1f, 0f);
        Float3 radiance = new(0f);
        Float3 deep = new(0.1f, 0.2f, 0.3f);
        Float3 faceOn = WaterOptics.WaterResponse(normal, new Float3(0f, 1f, 0f), sun, radiance, deep, 0.4f);
        Float3 grazing = WaterOptics.WaterResponse(normal, new Float3(1f, 0.01f, 0f), sun, radiance, deep, 0.4f);

        Assert.True(Luminance(grazing) > Luminance(faceOn));
    }

    [Fact]
    public void WaterOptics_ProducesFiniteResultsForDegenerateAndUnderwaterInputs()
    {
        Float3 normal = WaterOptics.WaterNormal(new Float2(4f, -8f), new Float2(0.5f, 2f), 1f, 2f);
        Float3 degenerate = WaterOptics.WaterResponse(
            new Float3(0f), new Float3(0f, -1f, 0f), new Float3(0f), new Float3(2f), new Float3(0.1f, 0.2f, 0.3f), 0f);
        Float3 underwater = WaterOptics.WaterResponse(
            normal, new Float3(0.3f, -0.8f, 0.2f), new Float3(0f, 1f, 0f),
            new Float3(4f, 3f, 2f), new Float3(0.1f, 0.2f, 0.3f), 0.2f);

        AssertFinite(normal);
        AssertFinite(degenerate);
        AssertFinite(underwater);
    }

    private static float Luminance(Float3 color) => color.x * 0.2126f + color.y * 0.7152f + color.z * 0.0722f;

    private static void AssertClose(Float3 expected, Float3 actual, float tolerance)
    {
        Assert.InRange(MathF.Abs(expected.x - actual.x), 0f, tolerance);
        Assert.InRange(MathF.Abs(expected.y - actual.y), 0f, tolerance);
        Assert.InRange(MathF.Abs(expected.z - actual.z), 0f, tolerance);
    }

    private static void AssertFinite(Float3 value)
    {
        Assert.True(float.IsFinite(value.x));
        Assert.True(float.IsFinite(value.y));
        Assert.True(float.IsFinite(value.z));
    }
}
