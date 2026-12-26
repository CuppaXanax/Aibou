using System.Numerics;
using Aibou.Rendering.Outdoors;
using Aibou.Rendering.Shaders.Modules.Lighting;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class WaterOpticsTests
{
    [Fact]
    public void SurfaceSampleMatchesDisplacementGradientAndTileBounds()
    {
        var calm = new WaterSurface().WithWaves(0f);
        var sea = calm.WithWaves(1.5f, 2f);
        const double x = 1_000_000_000.25, z = -8132.5;
        var tile = sea.CreateTile(x, z, 12, 6, 0f, (u, v) => (float)(u - x + 2 * (v - z) - 10));
        Assert.Equal((0f, Vector3.UnitY), calm.Sample(x, z, 3f));
        var anchor = WaterOpticsPhase.FromGlobalAnchor(x - 50, z + 25);
        float localHeight = WaterOptics.WaterHeight(new(50, -25), anchor, 6f, 1.5f);
        Assert.InRange(MathF.Abs(localHeight - sea.Sample(x, z, 3f).Height), 0f, 1e-5f);
        Assert.Equal(10f, tile.Vertices[0].TexCoord.X);
        Assert.Equal(-2f, tile.Vertices[6].TexCoord.X);
        Assert.InRange(Vector2.Distance(new(1, 2), tile.Vertices[0].TexCoord1), 0f, 1e-5f);
        for (int i = 0; i < 24; i++)
        {
            var (height, normal) = sea.Sample(x, z, i);
            Assert.InRange(height, tile.Bounds.Min.Y, tile.Bounds.Max.Y);
            float dx = (sea.Sample(x + 0.01, z, i).Height - sea.Sample(x - 0.01, z, i).Height) / 0.02f;
            float dz = (sea.Sample(x, z + 0.01, i).Height - sea.Sample(x, z - 0.01, i).Height) / 0.02f;
            Assert.InRange(Vector3.Distance(normal, Vector3.Normalize(new(-dx, 1, -dz))), 0f, 0.0005f);
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => sea.WithWaves(float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => sea.WithOptics(Vector3.Zero, Vector3.One, 0f));
    }

    [Fact]
    public void EnvironmentReflectionUsesDielectricWeightInsteadOfGradient()
    {
        Float3 up = new(0, 1, 0);
        Float3 atlas = new(1f, 0.4f, 0.05f);
        var reflected = WaterOptics.WaterReflection(up, up, up, default, default, 0.2f, atlas, true);
        AssertClose(atlas * 0.02f, reflected, 1e-6f);
    }

    [Fact]
    public void RefractionFollowsBedSlopeAndAbsorptionIncreasesWithDistance()
    {
        Float3 up = new(0, 1, 0);
        Float3 view = new(0.8f, 0.6f, 0f);
        float flat = WaterOptics.WaterPath(2f, default, up, view);
        Assert.Equal(2.5f, flat, 5);
        Assert.True(WaterOptics.WaterPath(2f, new Float2(-0.5f, 0), up, view) < flat);
        Assert.True(WaterOptics.WaterPath(2f, new Float2(0.5f, 0), up, view) > flat);
        AssertClose(new Float3(MathF.Exp(-2.5f)), WaterOptics.WaterTransmission(new(1f), new(0f), flat, 1f), 1e-6f);
        Assert.Equal(1f, WaterOptics.WaterFoam(0f, 1f));
        Assert.Equal(0.5f, WaterOptics.WaterFoam(0.5f, 1f));
        Assert.Equal(0f, WaterOptics.WaterFoam(2f, 1f));
        Assert.Equal(0f, WaterOptics.WaterFoam(0f, 0f));
    }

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
