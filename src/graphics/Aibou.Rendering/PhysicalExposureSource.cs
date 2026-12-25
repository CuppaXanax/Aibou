namespace Aibou.Rendering;

/// <summary>Selects the source of exposure used by physical imaging.</summary>
public enum PhysicalExposureSource : uint
{
    /// <summary>Use the legacy scene exposure multiplier.</summary>
    Legacy = 0,
    /// <summary>Calculate exposure from lens f-number, shutter time, and ISO.</summary>
    Manual = 1,
    /// <summary>Meter scene-linear luminance from unexposed frame samples.</summary>
    Metered = 2
}
