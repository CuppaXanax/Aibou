namespace Aibou.Rendering;

/// <summary>Describes the color and exposure conventions for a physical image.</summary>
/// <param name="Primaries">The image RGB primary chromaticities.</param>
/// <param name="WhitePoint">The image reference white point.</param>
/// <param name="InputTransfer">The transfer function of source pixels.</param>
/// <param name="OutputTransfer">The transfer function applied by the display transform.</param>
/// <param name="Alpha">The alpha convention used by the image.</param>
/// <param name="ExposureSource">The exposure source applied to the image.</param>
/// <param name="ExposureGain">The linear exposure gain applied to the image.</param>
/// <param name="DisplayTransform">The selected display tone transform.</param>
public readonly record struct PhysicalImageMetadata(
    string Primaries,
    string WhitePoint,
    string InputTransfer,
    string OutputTransfer,
    string Alpha,
    PhysicalExposureSource ExposureSource,
    double ExposureGain,
    PhysicalDisplayTransform DisplayTransform)
{
    /// <summary>Output RGB primaries used by the display signal.</summary>
    public string OutputPrimaries { get; init; } = "Rec.709";
    /// <summary>Output reference white point.</summary>
    public string OutputWhitePoint { get; init; } = "D65";
}
