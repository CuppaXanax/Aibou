namespace Aibou.Rendering;

/// <summary>Provides physical manual-exposure calculations without changing legacy exposure settings.</summary>
internal static class PhysicalExposure
{
    internal const double MeteringLog2LuminanceMinimum = -16d;
    internal const double MeteringLog2LuminanceMaximum = 15.5d;
    internal const int MeteringHistogramBinCount = 64;

    /// <summary>Calculates the camera exposure value using the EV100 convention.</summary>
    /// <param name="fNumber">The lens f-number, greater than zero.</param>
    /// <param name="exposureTimeSeconds">Exposure duration in seconds, greater than zero.</param>
    /// <param name="iso">The ISO sensitivity, greater than zero.</param>
    /// <returns><c>log2(fNumber² / exposureTimeSeconds * 100 / ISO)</c>.</returns>
    internal static double ComputeEv100(double fNumber, double exposureTimeSeconds, double iso)
    {
        ValidatePositiveFinite(fNumber, nameof(fNumber));
        ValidatePositiveFinite(exposureTimeSeconds, nameof(exposureTimeSeconds));
        ValidatePositiveFinite(iso, nameof(iso));

        return 2d * System.Math.Log2(fNumber) - System.Math.Log2(exposureTimeSeconds) +
            System.Math.Log2(100d) - System.Math.Log2(iso);
    }

    /// <summary>Calculates the manual linear exposure gain from EV100 and exposure compensation.</summary>
    /// <param name="fNumber">The lens f-number, greater than zero.</param>
    /// <param name="exposureTimeSeconds">Exposure duration in seconds, greater than zero.</param>
    /// <param name="iso">The ISO sensitivity, greater than zero.</param>
    /// <param name="compensationEv">Exposure compensation in stops; positive values brighten.</param>
    /// <returns><c>2^(compensationEv - EV100) / 1.2</c>.</returns>
    internal static double ComputeManualGain(
        double fNumber,
        double exposureTimeSeconds,
        double iso,
        double compensationEv)
    {
        ValidateFinite(compensationEv, nameof(compensationEv));

        double ev100 = ComputeEv100(fNumber, exposureTimeSeconds, iso);
        double gain = System.Math.Pow(2d, compensationEv - ev100) / 1.2d;
        if (!double.IsFinite(gain) || gain <= 0d)
        {
            throw new ArgumentOutOfRangeException(
                nameof(compensationEv),
                compensationEv,
                "The resulting manual exposure gain must be finite and greater than zero.");
        }

        return gain;
    }

    internal static double ComputeMeteredGain(double medianLuminance, double compensationEv)
    {
        ValidatePositiveFinite(medianLuminance, nameof(medianLuminance));
        ValidateFinite(compensationEv, nameof(compensationEv));

        double gain = 0.18d / medianLuminance * System.Math.Pow(2d, compensationEv);
        if (!double.IsFinite(gain) || gain <= 0d)
        {
            throw new ArgumentOutOfRangeException(
                nameof(compensationEv),
                compensationEv,
                "The resulting metered exposure gain must be finite and greater than zero.");
        }

        return gain;
    }

    private static void ValidatePositiveFinite(double value, string paramName)
    {
        if (!double.IsFinite(value) || value <= 0d)
        {
            throw new ArgumentOutOfRangeException(paramName, value, "The value must be finite and greater than zero.");
        }
    }

    private static void ValidateFinite(double value, string paramName)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(paramName, value, "The value must be finite.");
        }
    }
}
