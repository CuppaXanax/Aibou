using Aibou.Rendering;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PhysicalExposureTests
{
    [Fact]
    public void ComputeEv100_MatchesKnownExposureAndStopRatios()
    {
        Assert.Equal(15d, PhysicalExposure.ComputeEv100(16d, 1d / 128d, 100d), 12);

        double baseEv = PhysicalExposure.ComputeEv100(4d, 1d / 60d, 100d);
        Assert.Equal(baseEv + 2d, PhysicalExposure.ComputeEv100(8d, 1d / 60d, 100d), 12);
        Assert.Equal(baseEv + 1d, PhysicalExposure.ComputeEv100(4d, 1d / 120d, 100d), 12);
        Assert.Equal(baseEv - 1d, PhysicalExposure.ComputeEv100(4d, 1d / 60d, 200d), 12);
    }

    [Fact]
    public void ComputeManualGain_UsesCalibrationAndCompensationStopRatios()
    {
        double neutralGain = PhysicalExposure.ComputeManualGain(1d, 1d, 100d, 0d);

        Assert.Equal(1d / 1.2d, neutralGain, 12);
        Assert.Equal(neutralGain * 2d, PhysicalExposure.ComputeManualGain(1d, 1d, 100d, 1d), 12);
        Assert.Equal(neutralGain / 2d, PhysicalExposure.ComputeManualGain(1d, 1d, 100d, -1d), 12);
        Assert.Equal(
            PhysicalExposure.ComputeManualGain(16d, 1d / 128d, 100d, 0d) * 2d,
            PhysicalExposure.ComputeManualGain(16d, 1d / 128d, 100d, 1d),
            12);
    }

    [Theory]
    [InlineData(double.NaN, 1d, 100d)]
    [InlineData(double.PositiveInfinity, 1d, 100d)]
    [InlineData(1d, double.NegativeInfinity, 100d)]
    [InlineData(1d, 1d, double.NaN)]
    [InlineData(0d, 1d, 100d)]
    [InlineData(1d, 0d, 100d)]
    [InlineData(1d, 1d, -1d)]
    public void ExposureCalculations_RejectInvalidCameraInputs(double fNumber, double exposureTime, double iso)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PhysicalExposure.ComputeEv100(fNumber, exposureTime, iso));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PhysicalExposure.ComputeManualGain(fNumber, exposureTime, iso, 0d));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void ComputeManualGain_RejectsNonFiniteCompensation(double compensationEv)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PhysicalExposure.ComputeManualGain(1d, 1d, 100d, compensationEv));
    }

    [Fact]
    public void ComputeManualGain_RejectsResultsOutsideFinitePositiveRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PhysicalExposure.ComputeManualGain(1d, 1d, 100d, double.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PhysicalExposure.ComputeManualGain(1d, 1d, 100d, -double.MaxValue));
    }
}
