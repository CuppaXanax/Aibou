using Aibou.Rendering.Shaders.Modules;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class AtmosphereMediaTests
{
    [Theory]
    [InlineData(-0.8f)]
    [InlineData(-0.25f)]
    [InlineData(0.0f)]
    [InlineData(0.65f)]
    [InlineData(0.9f)]
    public void Phase_IsNormalizedOverTheSphere(float anisotropy)
    {
        const int samples = 20000;
        double integral = 0.0;
        for (int i = 0; i < samples; i++)
        {
            float cosine = -1.0f + (2.0f * (i + 0.5f) / samples);
            integral += AtmosphereMedia.Phase(cosine, anisotropy);
        }

        integral *= 2.0 * Math.PI * 2.0 / samples;
        Assert.InRange(integral, 0.999, 1.001);
    }

    [Fact]
    public void Phase_IsForwardPeakedForPositiveAnisotropy()
    {
        Assert.True(AtmosphereMedia.Phase(1.0f, 0.7f) > AtmosphereMedia.Phase(-1.0f, 0.7f));
        Assert.Equal(1.0f / (4.0f * MathF.PI), AtmosphereMedia.Phase(0.0f, 0.0f), 6);
    }

    [Fact]
    public void Transmittance_FollowsBeerLambertAndHandlesNegativeInputs()
    {
        Assert.Equal(MathF.Exp(-2.0f), AtmosphereMedia.Transmittance(0.5f, 4.0f), 6);
        Assert.Equal(1.0f, AtmosphereMedia.Transmittance(-1.0f, 4.0f));
        Assert.Equal(1.0f, AtmosphereMedia.Transmittance(0.5f, -4.0f));
    }

    [Fact]
    public void HeightDensity_IsSeaLevelRelativeAndDecaysWithAltitude()
    {
        Assert.Equal(1.0f, AtmosphereMedia.HeightDensity(0.0f, 8000.0f));
        Assert.Equal(1.0f, AtmosphereMedia.HeightDensity(-100.0f, 8000.0f));
        Assert.Equal(MathF.Exp(-1.0f), AtmosphereMedia.HeightDensity(8000.0f, 8000.0f), 6);
        Assert.Equal(0.0f, AtmosphereMedia.HeightDensity(100.0f, 0.0f));
    }

    [Fact]
    public void VolumeDensity_FadesAtBoxEdgesAndIsContinuousThere()
    {
        float inside = AtmosphereMedia.VolumeDensity(new Float3(0.0f, 0.0f, 0.0f), 0.2f, 3.0f, 0.0f);
        float nearEdge = AtmosphereMedia.VolumeDensity(new Float3(0.999f, 0.0f, 0.0f), 0.2f, 3.0f, 0.0f);
        float atEdge = AtmosphereMedia.VolumeDensity(new Float3(1.0f, 0.0f, 0.0f), 0.2f, 3.0f, 0.0f);

        Assert.Equal(1.0f, inside);
        Assert.InRange(nearEdge, 0.0f, 0.001f);
        Assert.Equal(0.0f, atEdge);
        Assert.Equal(0.0f, AtmosphereMedia.VolumeDensity(new Float3(1.1f, 0.0f, 0.0f), 0.2f, 3.0f, 1.0f));
    }

    [Fact]
    public void VolumeDensity_NoiseModulationRemainsBounded()
    {
        float density = AtmosphereMedia.VolumeDensity(new Float3(0.17f, -0.23f, 0.41f), 0.1f, 2.5f, 1.0f);

        Assert.InRange(density, 0.0f, 1.0f);
    }

    [Fact]
    public void CloudDensity_IsCoverageGatedAndSmoothAtLayerBoundaries()
    {
        const float baseHeight = 1000.0f;
        const float thickness = 2000.0f;
        Assert.Equal(0.0f, AtmosphereMedia.CloudDensity(new Float3(100.0f, 1500.0f, 200.0f), baseHeight, thickness, 0.0f, 500.0f));

        float bottomOutside = AtmosphereMedia.CloudDensity(new Float3(10.0f, baseHeight - 0.1f, 20.0f), baseHeight, thickness, 1.0f, 500.0f);
        float bottomInside = AtmosphereMedia.CloudDensity(new Float3(10.0f, baseHeight + 0.1f, 20.0f), baseHeight, thickness, 1.0f, 500.0f);
        float topInside = AtmosphereMedia.CloudDensity(new Float3(10.0f, baseHeight + thickness - 0.1f, 20.0f), baseHeight, thickness, 1.0f, 500.0f);
        float topOutside = AtmosphereMedia.CloudDensity(new Float3(10.0f, baseHeight + thickness + 0.1f, 20.0f), baseHeight, thickness, 1.0f, 500.0f);

        Assert.Equal(0.0f, bottomOutside);
        Assert.Equal(0.0f, topOutside);
        Assert.InRange(bottomInside, 0.0f, 0.001f);
        Assert.InRange(topInside, 0.0f, 0.001f);
        Assert.Equal(0.0f, AtmosphereMedia.CloudDensity(new Float3(0.0f), baseHeight, 0.0f, 1.0f, 500.0f));
    }
}
