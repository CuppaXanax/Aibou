using Aibou.Core.Time;
using Aibou.Rendering;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PhysicalLensTests
{
    [Theory]
    [InlineData(16.0 / 9.0)]
    [InlineData(9.0 / 16.0)]
    public void VerticalFitUsesSensorHeightForPortraitAndLandscape(double aspectRatio)
    {
        var lens = new PhysicalLens(50.0, 36.0, 24.0);

        PhysicalGate gate = lens.FitGate(aspectRatio);

        Assert.Equal(24.0, gate.HeightMillimeters);
        Assert.Equal(24.0 * aspectRatio, gate.WidthMillimeters, precision: 12);
        Assert.Equal(2.0 * Math.Atan(24.0 / 100.0), lens.GetVerticalFieldOfViewRadians(aspectRatio), precision: 12);
    }

    [Fact]
    public void HorizontalFitKeepsSensorWidthAndAdaptsVerticalFieldOfView()
    {
        var lens = new PhysicalLens(50.0, 36.0, 24.0);

        PhysicalGate portraitGate = lens.FitGate(9.0 / 16.0, PhysicalSensorFit.Horizontal);
        double portraitFov = lens.GetVerticalFieldOfViewRadians(9.0 / 16.0, PhysicalSensorFit.Horizontal);
        double landscapeFov = lens.GetVerticalFieldOfViewRadians(16.0 / 9.0, PhysicalSensorFit.Horizontal);

        Assert.Equal(36.0, portraitGate.WidthMillimeters);
        Assert.Equal(64.0, portraitGate.HeightMillimeters, precision: 12);
        Assert.True(portraitFov > landscapeFov);
    }

    [Theory]
    [InlineData(1.0 / 48.0, 24, 1, 0.5)]
    [InlineData(1.0 / 48.0, 48, 1, 1.0)]
    [InlineData(1001.0 / 24000.0, 24000, 1001, 1.0)]
    public void ShutterDurationConvertsUsingRationalFrameRate(
        double durationSeconds,
        int rateNumerator,
        int rateDenominator,
        double expectedFrames) =>
        Assert.Equal(expectedFrames, PhysicalLens.ShutterDurationToFrames(durationSeconds, new FrameRate(rateNumerator, rateDenominator)), precision: 12);

    [Fact]
    public void ShutterDurationConvertsUsingNonIntegerRationalFrameRate()
    {
        double frameDurationSeconds = 1001.0 / 24000.0;

        Assert.Equal(
            1.0,
            PhysicalLens.ShutterDurationToFrames(frameDurationSeconds, new FrameRate(24000, 1001)),
            precision: 12);
    }

    [Theory]
    [InlineData(0.0, 36.0, 24.0)]
    [InlineData(double.NaN, 36.0, 24.0)]
    [InlineData(double.PositiveInfinity, 36.0, 24.0)]
    [InlineData(50.0, 0.0, 24.0)]
    [InlineData(50.0, double.NegativeInfinity, 24.0)]
    [InlineData(50.0, 36.0, double.NaN)]
    public void LensRejectsInvalidOptics(
        double focalLengthMillimeters,
        double sensorWidthMillimeters,
        double sensorHeightMillimeters) =>
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new PhysicalLens(focalLengthMillimeters, sensorWidthMillimeters, sensorHeightMillimeters));

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void GateFitRejectsInvalidAspectRatio(double aspectRatio)
    {
        var lens = new PhysicalLens(50.0, 36.0, 24.0);

        Assert.Throws<ArgumentOutOfRangeException>(() => lens.FitGate(aspectRatio));
    }

    [Fact]
    public void GateFitRejectsUnknownSensorPolicy()
    {
        var lens = new PhysicalLens(50.0, 36.0, 24.0);

        Assert.Throws<ArgumentOutOfRangeException>(() => lens.FitGate(16.0 / 9.0, (PhysicalSensorFit)int.MaxValue));
    }

    [Theory]
    [InlineData(-0.001)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void ShutterConversionRejectsInvalidDuration(double durationSeconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => PhysicalLens.ShutterDurationToFrames(durationSeconds, new FrameRate(24)));
    }

    [Fact]
    public void ShutterConversionRejectsUninitializedFrameRate()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => PhysicalLens.ShutterDurationToFrames(0.5, default));
    }

    [Fact]
    public void DefaultLensCannotBeUsed()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => default(PhysicalLens).FitGate(16.0 / 9.0));
    }
}
