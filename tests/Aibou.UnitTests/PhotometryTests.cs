using System.Numerics;
using Aibou.Rendering.Lighting;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PhotometryTests
{
    [Fact]
    public void IsotropicFlux_ConvertsByFourPi()
    {
        Assert.Equal(3.0, Photometry.LumensToIsotropicCandela(12.0 * Math.PI), 12);
        Assert.Equal(0.0, Photometry.LumensToIsotropicCandela(0.0));
    }

    [Fact]
    public void Candela_ConvertsToLuxByInverseSquareDistance()
    {
        Assert.Equal(25.0, Photometry.CandelaToLux(100.0, 2.0, 0.1));
        Assert.Equal(400.0, Photometry.CandelaToLux(100.0, 0.1, 0.5));
    }

    [Theory]
    [InlineData(0.0, 1.5707963267948966, 20.0 * Math.PI, 20.0)]
    [InlineData(1.0471975511965976, 1.5707963267948966, 15.0 * Math.PI, 10.0)]
    public void SmoothstepCosineCone_IntegratesFluxToPeakCandela(
        double innerHalfAngle,
        double outerHalfAngle,
        double fluxLumens,
        double expectedPeakCandela)
    {
        Assert.Equal(
            expectedPeakCandela,
            Photometry.LumensToSmoothstepConePeakCandela(fluxLumens, innerHalfAngle, outerHalfAngle),
            12);
    }

    [Fact]
    public void InverseSquareAttenuation_UsesFiniteSourceRadiusAndSquaresDistance()
    {
        Assert.Equal(4.0, Photometry.InverseSquareAttenuation(0.1, 0.5));
        Assert.Equal(4.0, Photometry.InverseSquareAttenuation(0.5, 0.5));
        Assert.Equal(1.0, Photometry.InverseSquareAttenuation(1.0, 0.5));
        Assert.Equal(0.25, Photometry.InverseSquareAttenuation(2.0, 0.5));
    }

    [Fact]
    public void RangeAttenuation_IsIndependentAndReachesZeroAtRange()
    {
        Assert.Equal(1.0, Photometry.RangeAttenuation(0.0, 10.0));
        Assert.Equal(0.5625, Photometry.RangeAttenuation(5.0, 10.0));
        Assert.Equal(0.0, Photometry.RangeAttenuation(10.0, 10.0));
        Assert.Equal(0.0, Photometry.RangeAttenuation(12.0, 10.0));
        Assert.Equal(0.25, Photometry.InverseSquareAttenuation(2.0, 0.5));
    }

    [Fact]
    public void ChromaticityNormalization_ProducesUnitRec709Luminance()
    {
        Vector3 normalized = Photometry.NormalizeChromaticityToUnitLuminance(new Vector3(0.4f, 0.2f, 0.1f));
        Assert.Equal(1.0f, Vector3.Dot(normalized, new Vector3(0.2126f, 0.7152f, 0.0722f)), 6);
        Vector3 white = Photometry.ResolveUnitLuminanceColor(Vector3.One, 0.0f);
        Assert.Equal(1.0f, white.X, 6);
        Assert.Equal(1.0f, white.Y, 6);
        Assert.Equal(1.0f, white.Z, 6);
    }

    [Fact]
    public void KelvinColor_ProducesUnitLuminanceAndWarmerChromaticity()
    {
        Vector3 daylight = Photometry.KelvinToLinearRgb(6500.0f);
        Vector3 warm = Photometry.KelvinToLinearRgb(3000.0f);

        Assert.Equal(1.0f, Vector3.Dot(daylight, new Vector3(0.2126f, 0.7152f, 0.0722f)), 5);
        Assert.Equal(1.0f, Vector3.Dot(warm, new Vector3(0.2126f, 0.7152f, 0.0722f)), 5);
        Assert.Equal(1.0426f, daylight.X, 3);
        Assert.Equal(0.9838f, daylight.Y, 3);
        Assert.Equal(1.0349f, daylight.Z, 3);
        Assert.True(warm.X > warm.Y && warm.Y > warm.Z);
    }

    [Fact]
    public void PhysicalLightValidation_RejectsInvalidInputsBeforeUpload()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Photometry.ValidatePhysicalDirectional(Vector3.Zero, 100.0f, Vector3.One, 0.0f));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Photometry.ValidatePhysicalDirectional(-Vector3.UnitY, float.PositiveInfinity, Vector3.One, 0.0f));
        Assert.Equal(Vector3.Zero,
            Photometry.ValidatePhysicalDirectional(-Vector3.UnitY, 0.0f, Vector3.Zero, 0.0f));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Photometry.ValidatePhysicalLocal(Vector3.Zero, Vector3.Zero, 10.0f, 1.0f, Vector3.One, 0.0f, 0.1f, true, 0.8f, 0.9f));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Photometry.ValidatePhysicalLocal(Vector3.Zero, Vector3.Zero, 10.0f, float.MaxValue, Vector3.One, 0.0f, 0.0001f, false, 0.0f, 0.0f));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Photometry.ValidatePhysicalLocal(Vector3.Zero, Vector3.Zero, 10.0f, 1.0f, Vector3.One, 0.0f, 0.0f, false, 0.0f, 0.0f));
    }

    [Fact]
    public void PhotometricConversions_RejectInvalidDomains()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.LumensToIsotropicCandela(-1.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.LumensToIsotropicCandela(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.CandelaToLux(-1.0, 1.0, 0.1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.CandelaToLux(1.0, double.PositiveInfinity, 0.1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.LumensToSmoothstepConePeakCandela(-1.0, 0.0, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.LumensToSmoothstepConePeakCandela(1.0, 0.5, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.LumensToSmoothstepConePeakCandela(1.0, 0.0, double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.LumensToSmoothstepConePeakCandela(1.0, -0.1, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.LumensToSmoothstepConePeakCandela(1.0, 0.0, Math.PI + 0.1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.InverseSquareAttenuation(-1.0, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.InverseSquareAttenuation(1.0, 0.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.InverseSquareAttenuation(1.0, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.RangeAttenuation(-1.0, 1.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.RangeAttenuation(1.0, double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.NormalizeChromaticityToUnitLuminance(Vector3.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.NormalizeChromaticityToUnitLuminance(new Vector3(-1.0f, 1.0f, 1.0f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.KelvinToLinearRgb(float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.KelvinToLinearRgb(999.0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.KelvinToLinearRgb(25001.0f));
    }
}
