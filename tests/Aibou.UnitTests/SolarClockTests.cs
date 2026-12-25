using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Xunit;

namespace Aibou.UnitTests;

public sealed class SolarClockTests
{
    [Fact]
    public void DirectionToSun_AtLocalNoonOnEquinoxPointsNearlyUp()
    {
        Vector3 sun = SolarClock.DirectionToSun(12f, 0f, 81);

        Assert.InRange(sun.Y, 0.9999f, 1f);
        Assert.InRange(MathF.Abs(sun.X), 0f, 1e-5f);
        Assert.InRange(MathF.Abs(sun.Z), 0f, 0.002f);
    }

    [Fact]
    public void DirectionToSun_SolsticesChangeNorthernNoonElevationAndRemainSouthward()
    {
        Vector3 summer = SolarClock.DirectionToSun(12f, 45f, 172);
        Vector3 winter = SolarClock.DirectionToSun(12f, 45f, 355);

        Assert.True(summer.Y > winter.Y);
        Assert.True(summer.Z > 0f);
        Assert.True(winter.Z > 0f);
    }

    [Fact]
    public void DirectionToSun_IsBelowHorizonAtMidnight()
    {
        Vector3 midnight = SolarClock.DirectionToSun(0f, 45f, 355);

        Assert.True(midnight.Y < 0f);
    }

    [Fact]
    public void DirectionToSun_WrapsLocalTimeAndIsContinuousAcrossMidnight()
    {
        Vector3 midnight = SolarClock.DirectionToSun(0f, 45f, 172);
        Vector3 wrappedMidnight = SolarClock.DirectionToSun(24f, 45f, 172);
        Vector3 beforeMidnight = SolarClock.DirectionToSun(23.999f, 45f, 172);
        Vector3 afterMidnight = SolarClock.DirectionToSun(0.001f, 45f, 172);
        Vector3 negativeHour = SolarClock.DirectionToSun(-1f, 45f, 172);
        Vector3 lateHour = SolarClock.DirectionToSun(23f, 45f, 172);

        AssertVectorNearlyEqual(midnight, wrappedMidnight, 1e-6f);
        Assert.InRange(Vector3.Distance(beforeMidnight, afterMidnight), 0f, 0.001f);
        AssertVectorNearlyEqual(negativeHour, lateHour, 1e-6f);
    }

    [Fact]
    public void DirectionToSun_IsFiniteAndNormalizedAcrossLatitudesDatesAndHours()
    {
        foreach (float latitude in new[] { -90f, -45f, 0f, 45f, 90f })
        {
            foreach (float hour in new[] { -48f, 0f, 6f, 12f, 18f, 48f })
            {
                foreach (int day in new[] { 1, 81, 172, 266, 355, 366 })
                {
                    Vector3 sun = SolarClock.DirectionToSun(hour, latitude, day);
                    Assert.True(float.IsFinite(sun.X) && float.IsFinite(sun.Y) && float.IsFinite(sun.Z));
                    Assert.InRange(sun.Length(), 0.99999f, 1.00001f);
                }
            }
        }
    }

    [Fact]
    public void DirectionToSun_RejectsInvalidInputs()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SolarClock.DirectionToSun(float.NaN, 0f, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => SolarClock.DirectionToSun(12f, 91f, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => SolarClock.DirectionToSun(12f, 0f, 367));
    }

    [Fact]
    public void Apply_UsesTransmittedPhysicalSunlightAndPreservesShadowMatrix()
    {
        var scene = new RenderScene();
        scene.Camera.Position = new Vector3(0f, 1000f, 0f);
        scene.Atmosphere.SolarLux = 100000f;
        scene.Atmosphere.Aerosol = 0.5f;
        scene.Atmosphere.DayIblIntensity = 0.7f;
        Matrix4x4 shadowMatrix = Matrix4x4.CreateTranslation(1f, 2f, 3f);
        scene.SunLight.LightViewProjection = shadowMatrix;
        Vector3 toSun = SolarClock.DirectionToSun(12f, 0f, 81);

        SolarClock.Apply(scene, 12f, 0f, 81);

        Assert.Equal(-toSun, scene.SunLight.Direction);
        Assert.Equal(LightPhotometryMode.Physical, scene.SunLight.PhotometryMode);
        Assert.InRange(scene.SunLight.Intensity, 0f, scene.Atmosphere.SolarLux);
        Assert.True(scene.SunLight.Intensity > 0f);
        Assert.Equal(shadowMatrix, scene.SunLight.LightViewProjection);
        Assert.Equal(scene.Atmosphere.DayIblIntensity, scene.Sky.IblIntensity);
    }

    [Fact]
    public void Apply_FadesSunAndIblAtNightWithoutCompoundingDayIntensity()
    {
        var scene = new RenderScene();
        scene.Atmosphere.DayIblIntensity = 0.6f;

        SolarClock.Apply(scene, 0f, 45f, 355);
        Assert.Equal(0f, scene.SunLight.Intensity);
        Assert.Equal(0f, scene.Sky.IblIntensity);

        SolarClock.Apply(scene, 12f, 45f, 172);
        Assert.Equal(scene.Atmosphere.DayIblIntensity, scene.Sky.IblIntensity);

        SolarClock.Apply(scene, 0f, 45f, 355);
        Assert.Equal(0f, scene.Sky.IblIntensity);
    }

    private static void AssertVectorNearlyEqual(Vector3 expected, Vector3 actual, float tolerance)
    {
        Assert.InRange(Vector3.Distance(expected, actual), 0f, tolerance);
    }
}
