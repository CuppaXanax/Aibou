using System.Runtime.InteropServices;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PhysicalImagingSettingsTests
{
    [Fact]
    public void Metering_IsIsolatedByViewAndHonorsExplicitResetVersions()
    {
        var settings = new PhysicalImagingSettings
        {
            ExposureSource = PhysicalExposureSource.Metered,
            MeteringSpeedUp = 0d,
            MeteringSpeedDown = 0d
        };

        settings.MeterFrame(ConstantRgba(1f, 4), 0, 1, 1d, 0);
        settings.MeterFrame(ConstantRgba(4f, 4), 1, 1, 1d, 0);
        double viewZeroGain = settings.GetExposureGain(0);
        double viewOneGain = settings.GetExposureGain(1);

        Assert.InRange(viewZeroGain / viewOneGain, 3.9d, 4.1d);

        settings.MeterFrame(ConstantRgba(16f, 4), 0, 2, 2d, 1);
        Assert.True(settings.GetExposureGain(0) < viewZeroGain);
        Assert.Equal(viewOneGain, settings.GetExposureGain(1));
    }

    [Fact]
    public void PostCutExposureSelection_UsesInitialGainUntilTheNewFrameIsMetered()
    {
        var settings = new PhysicalImagingSettings
        {
            ExposureSource = PhysicalExposureSource.Metered,
            InitialMeteredGain = 0.75d,
            MeteringSpeedUp = 0d,
            MeteringSpeedDown = 0d
        };
        settings.MeterFrame(ConstantRgba(1f, 4), 0, 20, 1d, 7);
        Assert.NotEqual(settings.InitialMeteredGain, settings.GetExposureGain(0));

        double firstPostCutGain = settings.GetExposureGain(0, 8);

        Assert.Equal(settings.InitialMeteredGain, firstPostCutGain);
        Assert.Equal(0, settings.GetDiagnostics(0).SampledPixels);
        Assert.All(settings.GetDiagnostics(0).Histogram.ToArray(), bin => Assert.Equal(0, bin));

        settings.MeterFrame(ConstantRgba(4f, 4), 0, 1, 0d, 8);
        Assert.NotEqual(settings.InitialMeteredGain, settings.GetExposureGain(0, 8));
    }

    [Fact]
    public void Metering_DoesNotAdvanceAgainForRepeatedSampleFrame()
    {
        var settings = new PhysicalImagingSettings
        {
            ExposureSource = PhysicalExposureSource.Metered,
            MeteringSpeedUp = 10d,
            MeteringSpeedDown = 10d
        };
        settings.MeterFrame(ConstantRgba(1f, 1), 0, 10, 1d, 0);
        settings.MeterFrame(ConstantRgba(4f, 1), 0, 11, 2d, 0);
        double afterFrame = settings.GetExposureGain(0);

        settings.MeterFrame(ConstantRgba(16f, 1), 0, 11, 3d, 0);

        Assert.Equal(afterFrame, settings.GetExposureGain(0));
    }

    [Fact]
    public void Metering_BlackFrameHoldsExposureAndSampleLimitsAreDeterministic()
    {
        var settings = new PhysicalImagingSettings
        {
            ExposureSource = PhysicalExposureSource.Metered,
            MeteringSampleStride = 2,
            MaximumMeteringSamples = 2
        };
        settings.MeterFrame(ConstantRgba(1f, 8), 0, 1, 0d, 0);
        double initialGain = settings.GetExposureGain(0);

        settings.MeterFrame(ConstantRgba(0f, 8), 0, 2, 1d, 0);

        Assert.Equal(initialGain, settings.GetExposureGain(0));
        Assert.Equal(0, settings.GetDiagnostics(0).SampledPixels);
        Assert.Equal(2, settings.GetDiagnostics(0).IgnoredPixels);
    }

    [Fact]
    public void Metering_ReportsLuminanceOutsideHistogramRangeAsClamped()
    {
        var settings = new PhysicalImagingSettings { ExposureSource = PhysicalExposureSource.Metered };
        Half[] rgba = [ (Half)1e-6f, (Half)1e-6f, (Half)1e-6f, (Half)1f,
                        (Half)60000f, (Half)60000f, (Half)60000f, (Half)1f ];

        settings.MeterFrame(rgba, 0, 1, 0d, 0);

        PhysicalImagingDiagnostics diagnostics = settings.GetDiagnostics(0);
        Assert.Equal(1, diagnostics.LowClampedPixels);
        Assert.Equal(1, diagnostics.HighClampedPixels);
    }

    [Fact]
    public void Metering_ReusesPerViewStateWithoutSteadyStateAllocations()
    {
        var settings = new PhysicalImagingSettings { ExposureSource = PhysicalExposureSource.Metered };
        Half[] rgba = ConstantRgba(1f, 32);
        settings.MeterFrame(rgba, 0, 1, 0d, 0);
        settings.MeterFrame(rgba, 0, 2, 1d, 0);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long before = GC.GetAllocatedBytesForCurrentThread();

        settings.MeterFrame(rgba, 0, 3, 2d, 0);

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void FixedMeteringGain_SkipsReadbackAndOverridesMeteredHistory()
    {
        var settings = new PhysicalImagingSettings
        {
            ExposureSource = PhysicalExposureSource.Metered,
            FixedMeteringGain = 2.5d
        };

        Assert.False(settings.RequiresMetering);
        settings.MeterFrame(ConstantRgba(4f, 1), 0, 1, 1d, 0);
        Assert.Equal(2.5d, settings.GetExposureGain(0));
        Assert.Equal(0, settings.GetDiagnostics(0).SampledPixels);
    }

    [Fact]
    public void MoviePngDisplayTransform_ReturnsLinearFloatPixelsWithoutEncodingOrQuantizing()
    {
        var settings = new PhysicalImagingSettings
        {
            ExposureSource = PhysicalExposureSource.Legacy,
            DisplayTransform = PhysicalDisplayTransform.Linear,
            WhiteBalanceGains = new System.Numerics.Vector3(2f, 1f, 1f)
        };
        float[] rgba = [0.25f, 0.25f, 0.25f, 0.37f];

        settings.MoviePngDisplayTransform(rgba, 1, 1);

        Assert.Equal(0.5f, rgba[0]);
        Assert.Equal(0.25f, rgba[1]);
        Assert.Equal(0.25f, rgba[2]);
        Assert.Equal(0.37f, rgba[3]);
    }

    [Fact]
    public void Metering_ReportsUnitAndHistogramForDiagnosticInspection()
    {
        var settings = new PhysicalImagingSettings { ExposureSource = PhysicalExposureSource.Metered };
        settings.MeterFrame(ConstantRgba(2f, 8), 0, 1, 0d, 0);

        PhysicalImagingDiagnostics diagnostics = settings.GetDiagnostics(0);

        Assert.Equal(PhysicalLuminanceUnit.CandelaPerSquareMetre, diagnostics.LuminanceUnit);
        Assert.Equal(8, diagnostics.SampledPixels);
        Assert.Equal(PhysicalExposure.MeteringHistogramBinCount, diagnostics.Histogram.Length);
        Assert.Equal(8, diagnostics.Histogram.Span.ToArray().Sum());
    }

    [Fact]
    public void PostProcessConstants_FitSharedRootConstantAbiAndAlignWhiteBalance()
    {
        Assert.Equal(48, PostRootConstants.WordCount);
        Assert.Equal(192, Marshal.SizeOf<PostRootConstants>());
        Assert.Equal(184, Marshal.OffsetOf<PostRootConstants>(nameof(PostRootConstants.PhysicalDisplayViewLutIndex)).ToInt32());
        Assert.Equal(128, Marshal.OffsetOf<PostRootConstants>(nameof(PostRootConstants.WhiteBalanceGains)).ToInt32());
    }

    private static Half[] ConstantRgba(float value, int pixels)
    {
        var rgba = new Half[pixels * 4];
        for (int i = 0; i < pixels; i++)
        {
            rgba[i * 4] = (Half)value;
            rgba[i * 4 + 1] = (Half)value;
            rgba[i * 4 + 2] = (Half)value;
            rgba[i * 4 + 3] = (Half)1f;
        }

        return rgba;
    }
}
