using System.Numerics;
using Aibou.Rendering;
using Xunit;

namespace Aibou.UnitTests;

public sealed class LightProfileTests
{
    [Fact]
    public void Cookie_CopiesLinearSamples_AndUsesTopLeftBilinearUvSampling()
    {
        float[] source = [1.0f, 2.0f, 3.0f, 4.0f];
        var profile = new LightProfile(2, 2, source);
        source[0] = 99.0f;

        Assert.False(profile.IsIes);
        Assert.Equal(1.0f, profile.Sample(0.0f, 0.0f));
        Assert.Equal(2.0f, profile.Sample(1.0f, 0.0f));
        Assert.Equal(3.0f, profile.Sample(0.0f, 1.0f));
        Assert.Equal(4.0f, profile.Sample(1.0f, 1.0f));
        Assert.Equal(2.5f, profile.Sample(0.5f, 0.5f));
    }

    [Fact]
    public void Cookie_RejectsInvalidDimensionsSamplesAndValues()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LightProfile(0, 1, [1.0f]));
        Assert.Throws<ArgumentException>(() => new LightProfile(2, 2, [1.0f, 2.0f]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LightProfile(1, 1, [float.NaN]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LightProfile(1, 1, [-1.0f]));
    }

    [Fact]
    public void Ies_NormalizesPeakInterpolatesAndPreservesAsymmetricAzimuths()
    {
        LightProfile profile = LightProfile.ParseIes(AsymmetricIes);

        Assert.True(profile.IsIes);
        Assert.InRange(profile.Sample(0.25f, 0.5f), 10.0f / 24.0f - 1e-6f, 10.0f / 24.0f + 1e-6f);
        Assert.InRange(profile.Sample(0.75f, 0.5f), 22.0f / 24.0f - 1e-6f, 22.0f / 24.0f + 1e-6f);
        Assert.InRange(profile.Sample(0.125f, 0.25f), 0.25f - 1e-6f, 0.25f + 1e-6f);
    }

    [Fact]
    public void Ies_UsesNegativeYPolarAxis_AndBakeSamplesTexelCenters()
    {
        LightProfile profile = LightProfile.ParseIes(AsymmetricIes);
        var baked = new float[4 * 2];

        profile.Bake(baked, 4, 2);

        Assert.InRange(profile.SampleDirection(new Vector3(0.0f, -1.0f, 0.0f)), 1.0f / 12.0f - 1e-6f, 1.0f / 12.0f + 1e-6f);
        Assert.InRange(baked[2], 0.75f - 1e-6f, 0.75f + 1e-6f);
        Assert.InRange(baked[6], 10.0f / 12.0f - 1e-6f, 10.0f / 12.0f + 1e-6f);
    }

    [Theory]
    [InlineData(2, "Only Type C")]
    [InlineData(1, "tilt mode")]
    public void Ies_ReportsUnsupportedPhotometryAndTilt(int type, string diagnostic)
    {
        string data = type == 2
            ? AsymmetricIes.Replace(" 5 1 1", " 5 2 1", StringComparison.Ordinal)
            : AsymmetricIes.Replace("TILT=NONE", "TILT=INCLUDE", StringComparison.Ordinal);

        FormatException exception = Assert.Throws<FormatException>(() => LightProfile.ParseIes(data));

        Assert.Contains(diagnostic, exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Bake_ValidatesDimensionsAndDestinationCapacity()
    {
        var profile = new LightProfile(1, 1, [1.0f]);
        Assert.Throws<ArgumentOutOfRangeException>(() => profile.Bake(Span<float>.Empty, 0, 1));
        Assert.Throws<ArgumentException>(() => profile.Bake(Span<float>.Empty, 1, 1));
    }

    private const string AsymmetricIes = """
        IESNA:LM-63-2002
        [TEST] asymmetric
        TILT=NONE
        1 1000 2 3 5 1 1
        0 0 0
        1 1 1
        0 90 180
        0 90 180 270 360
        1 2 3
        4 5 6
        7 8 9
        10 11 12
        1 2 3
        """;
}
