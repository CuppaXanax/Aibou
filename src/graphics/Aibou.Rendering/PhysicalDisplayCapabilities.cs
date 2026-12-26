namespace Aibou.Rendering;

/// <summary>Display output modes reported by an adapter/window integration.</summary>
public readonly struct PhysicalDisplayCapabilities(
    bool supportsSdrSrgb,
    bool supportsHdr10Pq,
    bool supportsScRgb,
    float maximumLuminanceNits)
{
    /// <summary>Whether standard SDR output is available.</summary>
    public bool SupportsSdrSrgb { get; } = supportsSdrSrgb;
    /// <summary>Whether HDR10/PQ output is available.</summary>
    public bool SupportsHdr10Pq { get; } = supportsHdr10Pq;
    /// <summary>Whether scRGB output is available.</summary>
    public bool SupportsScRgb { get; } = supportsScRgb;
    /// <summary>Maximum reported display luminance in cd/m².</summary>
    public float MaximumLuminanceNits { get; } = maximumLuminanceNits;
}
