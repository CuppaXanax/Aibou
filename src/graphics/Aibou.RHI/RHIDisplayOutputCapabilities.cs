namespace Aibou.RHI;

/// <summary>Display signal modes supported by the configured presentation surface.</summary>
public sealed class RHIDisplayOutputCapabilities
{
    /// <summary>Creates output capabilities for a configured presentation surface.</summary>
    public RHIDisplayOutputCapabilities(bool supportsSdrSrgb, bool supportsHdr10Pq, bool supportsScRgb)
    {
        SupportsSdrSrgb = supportsSdrSrgb;
        SupportsHdr10Pq = supportsHdr10Pq;
        SupportsScRgb = supportsScRgb;
    }

    /// <summary>Whether SDR sRGB presentation is supported.</summary>
    public bool SupportsSdrSrgb { get; }
    /// <summary>Whether HDR10/PQ presentation is supported.</summary>
    public bool SupportsHdr10Pq { get; }
    /// <summary>Whether scRGB presentation is supported.</summary>
    public bool SupportsScRgb { get; }
}
