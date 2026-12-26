namespace Aibou.Rendering;

/// <summary>Requested display output signal.</summary>
public enum PhysicalDisplayOutputMode : byte
{
    /// <summary>Rec.709 SDR using the sRGB transfer function.</summary>
    SdrSrgb = 0,
    /// <summary>Rec.2020 HDR using SMPTE ST 2084 PQ.</summary>
    Hdr10Pq = 1,
    /// <summary>Linear Rec.709 scRGB, where 1.0 represents 80 cd/m².</summary>
    ScRgb = 2
}
