namespace Aibou.Rendering;

/// <summary>Immutable metering and histogram information for one view.</summary>
public sealed class PhysicalImagingDiagnostics
{
    private readonly int[] _histogram;

    internal PhysicalImagingDiagnostics(
        PhysicalExposureSource exposureSource,
        PhysicalLuminanceUnit luminanceUnit,
        double exposureGain,
        int sampledPixels,
        int ignoredPixels,
        int lowClampedPixels,
        int highClampedPixels,
        double clippedLowFraction,
        double clippedHighFraction,
        int[] histogram)
    {
        ExposureSource = exposureSource;
        LuminanceUnit = luminanceUnit;
        ExposureGain = exposureGain;
        SampledPixels = sampledPixels;
        IgnoredPixels = ignoredPixels;
        LowClampedPixels = lowClampedPixels;
        HighClampedPixels = highClampedPixels;
        ClippedLowFraction = clippedLowFraction;
        ClippedHighFraction = clippedHighFraction;
        _histogram = (int[])histogram.Clone();
        HistogramMinimumLog2Luminance = PhysicalExposure.MeteringLog2LuminanceMinimum;
        HistogramMaximumLog2Luminance = PhysicalExposure.MeteringLog2LuminanceMaximum;
    }

    /// <summary>Gets the exposure source selected for this view.</summary>
    public PhysicalExposureSource ExposureSource { get; }
    /// <summary>Gets the luminance unit used by the histogram.</summary>
    public PhysicalLuminanceUnit LuminanceUnit { get; }
    /// <summary>Gets the currently selected linear exposure gain.</summary>
    public double ExposureGain { get; }
    /// <summary>Gets the number of valid sampled pixels in the latest metering frame.</summary>
    public int SampledPixels { get; }
    /// <summary>Gets the number of invalid, transparent, or black samples in the latest metering frame.</summary>
    public int IgnoredPixels { get; }
    /// <summary>Gets the number of samples clamped below the histogram's log-luminance range.</summary>
    public int LowClampedPixels { get; }
    /// <summary>Gets the number of samples clamped above the histogram's log-luminance range.</summary>
    public int HighClampedPixels { get; }
    /// <summary>Gets the configured lower-tail exclusion fraction.</summary>
    public double ClippedLowFraction { get; }
    /// <summary>Gets the configured upper-tail exclusion fraction.</summary>
    public double ClippedHighFraction { get; }
    /// <summary>Gets the lowest base-two log luminance represented in the histogram.</summary>
    public double HistogramMinimumLog2Luminance { get; }
    /// <summary>Gets the highest base-two log luminance represented in the histogram.</summary>
    public double HistogramMaximumLog2Luminance { get; }
    /// <summary>Gets the logarithmic luminance histogram.</summary>
    public ReadOnlyMemory<int> Histogram => _histogram;
}
