using Aibou.Rendering.Shaders.Modules;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class AtmosphereSkyTests
{
    [Fact]
    public void GroundReturnUsesProjectedSolarIlluminance()
    {
        var view = new Float3(0f, -1f, 0f);
        var sun = new Float3(0.8f, 0.6f, 0f);
        var ground = AtmosphereSky.Radiance(view, sun, 100000f, 0f, 1f, 0f);
        var direct = AtmosphereSky.SunTransmittance(sun.y, 0f, 1f);
        var expected = direct * (100000f * sun.y * 0.15f / MathF.PI);
        Assert.InRange(MathF.Abs(ground.x - expected.x), 0f, 0.001f);
        Assert.InRange(MathF.Abs(ground.z - expected.z), 0f, 0.001f);
    }

    [Fact]
    public void SunTransmittance_IsZeroBelowTheHorizonAndIncreasesWithElevation()
    {
        Float3 below = AtmosphereSky.SunTransmittance(-0.01f, 0.0f, 1.0f);
        Float3 horizon = AtmosphereSky.SunTransmittance(0.0f, 0.0f, 1.0f);
        Float3 low = AtmosphereSky.SunTransmittance(0.05f, 0.0f, 1.0f);
        Float3 high = AtmosphereSky.SunTransmittance(0.8f, 0.0f, 1.0f);

        Assert.Equal(new Float3(0.0f), below);
        Assert.Equal(new Float3(0.0f), horizon);
        Assert.True(low.x < high.x && low.y < high.y && low.z < high.z);
        Assert.True(high.x > 0.0f && high.y > 0.0f && high.z > 0.0f);
    }

    [Fact]
    public void SunTransmittance_HigherAltitudeAndLowerAerosolReduceExtinction()
    {
        Float3 seaLevel = AtmosphereSky.SunTransmittance(0.2f, 0.0f, 1.0f);
        Float3 highAltitude = AtmosphereSky.SunTransmittance(0.2f, 5000.0f, 1.0f);
        Float3 clearAir = AtmosphereSky.SunTransmittance(0.2f, 0.0f, 0.2f);

        Assert.True(seaLevel.x < highAltitude.x && seaLevel.y < highAltitude.y && seaLevel.z < highAltitude.z);
        Assert.True(seaLevel.x < clearAir.x && seaLevel.y < clearAir.y && seaLevel.z < clearAir.z);
    }

    [Fact]
    public void Radiance_ProvidesNightFloorAndDaylightScattering()
    {
        Float3 view = new Float3(0.0f, 1.0f, 0.0f);
        Float3 sun = new Float3(0.0f, 1.0f, 0.0f);
        Float3 night = AtmosphereSky.Radiance(view, sun, 0.0f, 0.0f, 1.0f, 0.25f);
        Float3 day = AtmosphereSky.Radiance(view, sun, 120000.0f, 0.0f, 1.0f, 0.25f);

        Assert.Equal(new Float3(0.25f), night);
        Assert.True(day.x > night.x && day.y > night.y && day.z > night.z);
    }

    [Fact]
    public void Radiance_ProducesHorizonAndGroundRadianceAndRemainsFinite()
    {
        Float3 sun = new Float3(0.0f, 0.35f, 0.93675f);
        Float3 zenith = AtmosphereSky.Radiance(new Float3(0.0f, 1.0f, 0.0f), sun, 120000.0f, 0.0f, 1.0f, 0.1f);
        Float3 horizon = AtmosphereSky.Radiance(new Float3(1.0f, 0.0f, 0.0f), sun, 120000.0f, 0.0f, 1.0f, 0.1f);
        Float3 ground = AtmosphereSky.Radiance(new Float3(0.0f, -1.0f, 0.0f), sun, 120000.0f, 0.0f, 1.0f, 0.1f);

        Assert.True(horizon.x > 0.0f && horizon.y > 0.0f && horizon.z > 0.0f);
        Assert.True(ground.x > 0.1f && ground.y > 0.1f && ground.z > 0.1f);
        Assert.True(IsFinite(zenith) && IsFinite(horizon) && IsFinite(ground));
    }

    [Fact]
    public void Radiance_ProducesTwilightWhenTheSunIsJustBelowTheHorizon()
    {
        Float3 sun = new Float3(0.9999875f, -0.00499998f, 0.0f);
        Float3 view = new Float3(1.0f, 0.04f, 0.0f);
        Float3 twilight = AtmosphereSky.Radiance(view, sun, 120000.0f, 0.0f, 1.0f, 0.1f);

        Assert.True(twilight.x > 0.1f && twilight.y > 0.1f && twilight.z > 0.1f);
        Assert.Equal(new Float3(0.0f), AtmosphereSky.SunTransmittance(sun.y, 0.0f, 1.0f));
    }

    private static bool IsFinite(Float3 value) =>
        float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
}
