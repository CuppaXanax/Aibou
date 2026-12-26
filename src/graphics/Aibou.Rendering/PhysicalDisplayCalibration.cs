using System.Numerics;

namespace Aibou.Rendering;

/// <summary>Display characterization used to create a calibrated output signal.</summary>
public sealed class PhysicalDisplayCalibration
{
    /// <summary>Display reference white / paper white in cd/m².</summary>
    public float PaperWhiteNits { get; init; } = 100f;
    /// <summary>Peak display luminance in cd/m².</summary>
    public float PeakLuminanceNits { get; init; } = 100f;
    /// <summary>Black level in cd/m².</summary>
    public float BlackLuminanceNits { get; init; }
    /// <summary>Per-channel display calibration multiplier.</summary>
    public Vector3 CalibrationGains { get; init; } = Vector3.One;
    /// <summary>Stable identity for the measured display calibration.</summary>
    public string CalibrationId { get; init; } = "uncalibrated";

    /// <summary>Validates luminance and gain calibration values.</summary>
    public void Validate()
    {
        if (!float.IsFinite(PaperWhiteNits) || PaperWhiteNits <= 0f ||
            !float.IsFinite(PeakLuminanceNits) || PeakLuminanceNits < PaperWhiteNits ||
            !float.IsFinite(BlackLuminanceNits) || BlackLuminanceNits < 0f ||
            BlackLuminanceNits >= PeakLuminanceNits ||
            !float.IsFinite(CalibrationGains.X) || CalibrationGains.X <= 0f ||
            !float.IsFinite(CalibrationGains.Y) || CalibrationGains.Y <= 0f ||
            !float.IsFinite(CalibrationGains.Z) || CalibrationGains.Z <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(PhysicalDisplayCalibration),
                "Display calibration luminance and RGB gains must be finite and in range.");
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(CalibrationId);
    }
}
