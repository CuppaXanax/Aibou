using System.Numerics;

namespace Aibou.Rendering;

/// <summary>Deterministic display-mode selection with explicit SDR fallback.</summary>
public static class PhysicalDisplayOutput
{
    private static readonly PhysicalDisplayCalibration NeutralCalibration = new();

    /// <summary>Selects the requested mode when available, falling back from HDR10 to scRGB then SDR.</summary>
    public static PhysicalDisplayOutputMode SelectMode(
        PhysicalDisplayOutputMode requested,
        PhysicalDisplayCapabilities capabilities)
    {
        if ((byte)requested > (byte)PhysicalDisplayOutputMode.ScRgb)
        {
            throw new ArgumentOutOfRangeException(nameof(requested));
        }

        return requested switch
        {
            PhysicalDisplayOutputMode.Hdr10Pq when capabilities.SupportsHdr10Pq =>
                PhysicalDisplayOutputMode.Hdr10Pq,
            PhysicalDisplayOutputMode.Hdr10Pq when capabilities.SupportsScRgb =>
                PhysicalDisplayOutputMode.ScRgb,
            PhysicalDisplayOutputMode.Hdr10Pq when capabilities.SupportsSdrSrgb =>
                PhysicalDisplayOutputMode.SdrSrgb,
            PhysicalDisplayOutputMode.ScRgb when capabilities.SupportsScRgb =>
                PhysicalDisplayOutputMode.ScRgb,
            PhysicalDisplayOutputMode.ScRgb when capabilities.SupportsHdr10Pq =>
                PhysicalDisplayOutputMode.Hdr10Pq,
            PhysicalDisplayOutputMode.ScRgb when capabilities.SupportsSdrSrgb =>
                PhysicalDisplayOutputMode.SdrSrgb,
            PhysicalDisplayOutputMode.SdrSrgb when capabilities.SupportsSdrSrgb =>
                PhysicalDisplayOutputMode.SdrSrgb,
            PhysicalDisplayOutputMode.SdrSrgb when capabilities.SupportsScRgb =>
                PhysicalDisplayOutputMode.ScRgb,
            PhysicalDisplayOutputMode.SdrSrgb when capabilities.SupportsHdr10Pq =>
                PhysicalDisplayOutputMode.Hdr10Pq,
            _ => PhysicalDisplayOutputMode.SdrSrgb
        };
    }

    /// <summary>Encodes display-linear Rec.709 color to sRGB, HDR10 PQ, or scRGB signal values.</summary>
    public static Vector3 Encode(
        Vector3 displayLinearRec709,
        PhysicalDisplayOutputMode mode,
        PhysicalDisplayCalibration calibration)
    {
        ArgumentNullException.ThrowIfNull(calibration);
        calibration.Validate();
        if ((byte)mode > (byte)PhysicalDisplayOutputMode.ScRgb)
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }
        return EncodeValidated(displayLinearRec709, mode, calibration);
    }

    internal static PhysicalDisplayCalibration GetNeutralCalibration() => NeutralCalibration;

    internal static Vector3 EncodeValidated(
        Vector3 displayLinearRec709,
        PhysicalDisplayOutputMode mode,
        PhysicalDisplayCalibration calibration)
    {
        Vector3 corrected = Vector3.Max(displayLinearRec709, Vector3.Zero) * calibration.CalibrationGains;
        if (mode == PhysicalDisplayOutputMode.SdrSrgb)
        {
            return PhysicalColorScience.EncodeFromWorkingLinear(corrected, PhysicalColorEncoding.SrgbDisplay);
        }

        float peakInReferenceWhites = calibration.PeakLuminanceNits / calibration.PaperWhiteNits;
        corrected = new Vector3(
            MapHighlight(corrected.X, peakInReferenceWhites),
            MapHighlight(corrected.Y, peakInReferenceWhites),
            MapHighlight(corrected.Z, peakInReferenceWhites));
        Vector3 nits = corrected * calibration.PaperWhiteNits;
        if (mode == PhysicalDisplayOutputMode.ScRgb)
        {
            return nits / 80f;
        }

        Vector3 rec2020 = PhysicalColorScience.ConvertPrimaries(
            nits, PhysicalColorPrimaries.Rec709, PhysicalColorPrimaries.Rec2020);
        return new Vector3(
            PhysicalColorScience.EncodeTransfer(rec2020.X, PhysicalTransferFunction.Pq, 1f),
            PhysicalColorScience.EncodeTransfer(rec2020.Y, PhysicalTransferFunction.Pq, 1f),
            PhysicalColorScience.EncodeTransfer(rec2020.Z, PhysicalTransferFunction.Pq, 1f));
    }

    private static float MapHighlight(float value, float peakInReferenceWhites)
    {
        float knee = MathF.Min(1f, peakInReferenceWhites * 0.75f);
        if (value <= knee)
        {
            return value;
        }
        float shoulder = MathF.Max(peakInReferenceWhites - knee, 1e-5f);
        return knee + shoulder * (1f - MathF.Exp(-(value - knee) / shoulder));
    }
}
