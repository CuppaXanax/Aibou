namespace Aibou.Rhi;

/// <summary>Display signal requested for a window swap chain.</summary>
public enum RhiDisplayOutputMode : byte
{
    /// <summary>SDR Rec.709 with an sRGB transfer function.</summary>
    SdrSrgb,
    /// <summary>HDR10 Rec.2020 with the SMPTE ST 2084/PQ transfer function.</summary>
    Hdr10Pq,
    /// <summary>Extended-linear Rec.709 scRGB signal.</summary>
    ScRgb
}
