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
    public void PhotometricConversions_RejectInvalidDomains()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.LumensToIsotropicCandela(-1.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.LumensToIsotropicCandela(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.LumensToSmoothstepConePeakCandela(-1.0, 0.0, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.LumensToSmoothstepConePeakCandela(1.0, 0.5, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.LumensToSmoothstepConePeakCandela(1.0, 0.0, double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.LumensToSmoothstepConePeakCandela(1.0, -0.1, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.LumensToSmoothstepConePeakCandela(1.0, 0.0, Math.PI + 0.1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.InverseSquareAttenuation(-1.0, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.InverseSquareAttenuation(1.0, 0.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Photometry.InverseSquareAttenuation(1.0, double.NaN));
    }
}
